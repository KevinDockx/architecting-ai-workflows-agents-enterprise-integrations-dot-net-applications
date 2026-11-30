using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NorthglassOnboarding.Application.Analysis;

namespace NorthglassOnboarding.Infrastructure.Analysis;

/// <summary>
/// Asks the configured model to read one document and fill in the analysis
/// contract.
/// The request is deliberately narrow: this document, these named fields, this
/// shape.
/// </summary>
internal sealed class ModelDocumentAnalyzer(IChatClient chatClient,
    IOptions<FoundryOptions> options,
    TimeProvider timeProvider,
    ILogger<ModelDocumentAnalyzer> logger) : IDocumentAnalyzer
{
    private const string SystemPrompt =
        (
            "You read one supporting document from a subcontractor "
            + "onboarding case and report the\nvalues it states. You "
            + "propose; you do not decide. Nothing you return changes a "
            + "case.\n\nRules:\n- Only report a value that is written in the "
            + "document. Never infer, complete or correct one.\n- Leave a "
            + "field null when the document does not state it.\n- "
            + "documentType must be exactly one of: SkillsProfile, "
            + "StatementOfWork, InsuranceCertificate, Unknown.\n- dailyRate "
            + "must be a plain number with a dot as the decimal separator "
            + "and no currency symbol.\n- startDate, endDate and "
            + "insuranceExpiryDate must use the yyyy-MM-dd format.\n- "
            + "statedRole must be the role title as written.\n- "
            + "inconsistencies lists short statements about values that "
            + "contradict each other inside\n  this document. Do not "
            + "compare the document against anything outside it."
        );

    /// <summary>
    /// JSON schema support varies by deployment. Once a deployment has rejected
    /// the schema
    /// response format, stop asking for it. A race here costs at most one extra
    /// failed call.
    /// </summary>
    private volatile bool _jsonSchemaRejected;

    public async Task<DocumentAnalysisOutcome> AnalyzeAsync(DocumentAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var messages = BuildMessages(request);
        var modelId = chatClient
            .GetService<ChatClientMetadata>()?.DefaultModelId
            ?? options.Value.DeploymentName
            ?? "unknown";

        ChatResponse<DocumentAnalysis> response;

        try
        {
            response = await SendAsync(messages,
                !_jsonSchemaRejected,
                cancellationToken);
        }
        catch (ClientResultException exception) when (!_jsonSchemaRejected
            && IsResponseFormatRejection(exception))
        {
            logger.LogWarning(exception,
                (
                    "Deployment '{Deployment}' rejected a JSON schema "
                    + "response format. Falling back to plain JSON output."
                ),
                modelId);

            _jsonSchemaRejected = true;

            try
            {
                response = await SendAsync(messages,
                    useJsonSchema: false,
                    cancellationToken);
            }
            catch (ClientResultException fallbackFailure)
            {
                throw Unavailable(fallbackFailure);
            }
        }
        catch (ClientResultException exception)
        {
            throw Unavailable(exception);
        }

        var producedAt = timeProvider.GetUtcNow();

        if (!response.TryGetResult(out var analysis))
        {
            return new DocumentAnalysisOutcome(request.DocumentId,
                modelId,
                producedAt,
                Analysis: null,
                FailureReason: "The model response could not be read as the analysis contract.");
        }

        return new DocumentAnalysisOutcome(request.DocumentId,
            modelId,
            producedAt,
            analysis,
            FailureReason: null);
    }

    private Task<ChatResponse<DocumentAnalysis>> SendAsync(IList<ChatMessage> messages,
        bool useJsonSchema,
        CancellationToken cancellationToken) =>
        chatClient.GetResponseAsync<DocumentAnalysis>(messages,
            options: null,
            useJsonSchemaResponseFormat: useJsonSchema,
            cancellationToken: cancellationToken);

    private static List<ChatMessage> BuildMessages(DocumentAnalysisRequest request) =>
    [
        new(ChatRole.System,
            SystemPrompt),
        new(ChatRole.User,
            $"""
             Submitted document type: {request.SubmittedDocumentType}
             File name: {request.FileName}

             --- DOCUMENT TEXT ---
             {request.TextContent}
             --- END OF DOCUMENT TEXT ---
             """)
    ];

    /// <summary>
    /// A deployment that cannot honour the requested response format answers
    /// with a client
    /// error, so the fallback is attempted for those and only those. The
    /// case-preparation
    /// agents use the same detection.
    /// </summary>
    internal static bool IsResponseFormatRejection(ClientResultException exception) =>
        exception.Status is 400 or 422;

    private static DocumentAnalysisUnavailableException Unavailable(ClientResultException exception) =>
        new($"The model could not be reached for document analysis: {exception.Message}",
            exception);
}
