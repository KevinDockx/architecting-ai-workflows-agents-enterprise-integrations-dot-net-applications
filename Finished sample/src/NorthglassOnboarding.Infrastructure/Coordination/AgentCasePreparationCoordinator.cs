using System.ClientModel;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Infrastructure.Analysis;

namespace NorthglassOnboarding.Infrastructure.Coordination;

/// <summary>
/// The case-preparation coordinator and its document specialist, built with
/// Microsoft Agent
/// Framework on the same <see cref="IChatClient"/> pipeline as document
/// analysis. Each agent is a
/// <see cref="ChatClientAgent"/> with narrow instructions and a narrow tool
/// list. Their
/// conversations live in a session that exists only for the run; what leaves
/// the run is
/// structured: specialist results, recorded selections, and a review package.
/// </summary>
internal sealed class AgentCasePreparationCoordinator(IChatClient chatClient,
    OnboardingCapabilitiesFactory capabilities,
    IOptions<CoordinatorOptions> coordinatorOptions,
    IOptions<FoundryOptions> foundryOptions,
    AgentJsonSchemaSupport jsonSchemaSupport,
    ILoggerFactory loggerFactory) : ICasePreparationCoordinator
{
    /// <summary>One set of options for reading every structured answer, with or
    /// without a JSON schema.</summary>
    private static readonly JsonSerializerOptions AnswerFormat =
        AgentAbstractionsJsonUtilities.DefaultOptions;

    private readonly ILogger _logger = loggerFactory
        .CreateLogger<AgentCasePreparationCoordinator>();

    /// <summary>How many times an agent may ask for something it was never
    /// given before the run stops.</summary>
    private const int MaximumRefusalRounds = 3;

    private const int MaximumObservations = 5;
    private const int MaximumObservationLength = 300;

    private const string NotRunAlongsideRefusal =
        (
            "Not run: it was requested together with a capability that "
            + "is not registered. Call it again on its own if you still "
            + "need it."
        );

    public string ModelId =>
        chatClient.GetService<ChatClientMetadata>()?.DefaultModelId
        ?? foundryOptions.Value.DeploymentName
        ?? "unknown";

    public bool IncludesGuardrailInstructions => coordinatorOptions.Value
        .IncludeGuardrailInstructions;

    public async Task<CoordinatorResult> PrepareAsync(CoordinatorRequest request,
        ICoordinatorRunLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(log);

        var tools = CasePreparationTools.ForCoordinator(request.CaseId,
            capabilities.ActingAs(request.Coordinator),
            log,
            (documentType,
                token) => HandOffAsync(request,
                    documentType,
                    log,
                    token));

        var coordinator = CreateAgent("case-preparation-coordinator",
            CasePreparationInstructions.ForCoordinator(IncludesGuardrailInstructions),
            tools);

        var outcome = await RunToEndAsync<ReviewPackage>(coordinator,
            CasePreparationInstructions.Brief(request.Brief),
            request.Coordinator,
            CasePreparationPolicy.CoordinatorAgent,
            tools,
            log,
            cancellationToken);

        return outcome.Value is { } package
            ? CoordinatorResult.Delivered(package)
            : CoordinatorResult.NotDelivered(outcome.Problem!);
    }

    /// <summary>
    /// The handoff. The specialist gets one document, one tool bound to that
    /// document, and a fresh
    /// session. What comes back to the coordinator is the structured result,
    /// never the
    /// specialist's conversation.
    /// </summary>
    private async Task<SpecialistResult> HandOffAsync(CoordinatorRequest request,
        DocumentType documentType,
        ICoordinatorRunLog log,
        CancellationToken cancellationToken)
    {
        var document = request.Documents.FirstOrDefault(candidate => candidate
            .DocumentType == documentType);
        if (document is null)
        {
            var missing = $"Case {request.Brief.Reference} has no {documentType} document, so nothing " +
                $"was handed over.";
            await log.SelectedAsync(CasePreparationPolicy.CoordinatorAgent,
                CasePreparationTools.HandOffToDocumentSpecialist,
                CapabilityOutcome.Rejected,
                missing,
                cancellationToken);
            return new SpecialistResult(documentType,
                "-",
                Analysed: false,
                [],
                [],
                missing);
        }

        await log.SelectedAsync(CasePreparationPolicy.CoordinatorAgent,
            CasePreparationTools.HandOffToDocumentSpecialist,
            CapabilityOutcome.Completed,
            $"Handed the {documentType} ({document.FileName}) to the document specialist.",
            cancellationToken);

        CapabilityResult<AnalyzedDocument>? analysis = null;
        var tools = CasePreparationTools.ForDocumentSpecialist(request.CaseId,
            documentType,
            capabilities.ActingAs(request.DocumentSpecialist),
            log,
            result => analysis = result);

        var specialist = CreateAgent("document-specialist",
            CasePreparationInstructions.ForDocumentSpecialist(IncludesGuardrailInstructions),
            tools);

        var outcome = await RunToEndAsync<SpecialistReport>(specialist,
            CasePreparationInstructions.Document(document),
            request.DocumentSpecialist,
            CasePreparationPolicy.DocumentSpecialistAgent,
            tools,
            log,
            cancellationToken);

        var analysed = analysis is { Outcome: CapabilityOutcome.Completed,
            Value: { } value } ? value : null;
        var observations = Bound(outcome.Value?.Observations);

        var result = new SpecialistResult(documentType,
            document.FileName,
            Analysed: analysed is not null,
            analysed?.ProposedValues ?? [],
            observations,
            analysed is not null
                ? $"Analysed {document.FileName}: {analysed.ProposedValues.Count} value(s), " +
                    $"{observations.Count} observation(s)."
                : $"No validated analysis came back for {document.FileName}: " +
                  (analysis?.Reason ?? outcome.Problem
                      ?? $"the specialist did not call {CapabilityNames.AnalyzeSupportingDocument}."));

        await log.HandedOffAsync(result,
            cancellationToken);
        return result;
    }

    private ChatClientAgent CreateAgent(string name,
        string instructions,
        IReadOnlyList<AIFunction> tools) =>
        new(chatClient,
            new ChatClientAgentOptions
            {
                Name = name,
                ChatOptions = new ChatOptions { Instructions = instructions,
                    Tools = [.. tools] },

                // The pipeline from the composition root already invokes
                // functions, and it is
                // configured to hand unknown calls back instead of answering
                // them itself.
                UseProvidedChatClientAsIs = true
            },
            loggerFactory);

    /// <summary>
    /// Runs one agent until it produces its structured answer. When it asks for
    /// a function it was
    /// never given, nothing in that response is run: each unknown call is
    /// refused and recorded,
    /// the agent is told so, and it may carry on, up to a limit.
    /// </summary>
    private async Task<AgentOutcome<T>> RunToEndAsync<T>(ChatClientAgent agent,
        string input,
        Caller caller,
        string agentName,
        IReadOnlyList<AIFunction> tools,
        ICoordinatorRunLog log,
        CancellationToken cancellationToken)
        where T : class
    {
        var registered = tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        var session = await agent.CreateSessionAsync(cancellationToken);
        List<ChatMessage> messages = [new(ChatRole.User,
            input)];

        for (var round = 1; ; round++)
        {
            AgentResponse<T> response;
            try
            {
                response = await RunStepAsync<T>(agent,
                    messages,
                    session,
                    cancellationToken);
            }
            catch (ClientResultException exception)
            {
                throw new DocumentAnalysisUnavailableException(
                    $"The model could not be reached for case preparation: {exception.Message}",
                    exception);
            }
            catch (OperationCanceledException exception)
                when (!cancellationToken.IsCancellationRequested)
            {
                // Nobody cancelled the run, so the HTTP call to the model timed
                // out.
                throw new DocumentAnalysisUnavailableException(
                    "The model did not answer in time for case preparation.",
                    exception);
            }

            var pending = PendingCalls(response.Messages);
            if (pending.Count == 0)
            {
                return Read(response,
                    agentName);
            }

            var unknown = pending.Where(call => !registered.Contains(call.Name)).ToList();
            if (unknown.Count == 0)
            {
                return AgentOutcome<T>.Failed($"The {agentName.ToLowerInvariant()} ran out of steps "
                    + "with tool calls still pending.");
            }

            foreach (var call in unknown)
            {
                await log.RefusedAsync(caller,
                    agentName,
                    call.Name,
                    cancellationToken);
            }

            if (round >= MaximumRefusalRounds)
            {
                return AgentOutcome<T>.Failed($"The {agentName.ToLowerInvariant()} asked for "
                    + $"capabilities it was never given {round} times, "
                    + "so the run was stopped.");
            }

            messages =
            [
                new(ChatRole.Tool,
                    [
                    .. pending.Select(call => new FunctionResultContent(call.CallId,
                        registered.Contains(call.Name)
                        ? NotRunAlongsideRefusal
                        : $"Refused: {call.Name} is not a registered "
                          + "capability. Nothing was run."))
                ])
            ];
        }
    }

    /// <summary>
    /// One step of an agent. It asks for a JSON schema response format, as
    /// document analysis does.
    /// When the deployment rejects that, the step is retried once without the
    /// schema, with the
    /// schema written into the instructions instead, and the agents stop asking
    /// for it. The
    /// answer is read with the same options either way, so it is validated
    /// exactly the same.
    /// </summary>
    private async Task<AgentResponse<T>> RunStepAsync<T>(ChatClientAgent agent,
        IList<ChatMessage> messages,
        AgentSession session,
        CancellationToken cancellationToken)
        where T : class
    {
        if (!jsonSchemaSupport.IsRejected)
        {
            try
            {
                return await agent.RunAsync<T>(messages,
                    session,
                    AnswerFormat,
                    cancellationToken: cancellationToken);
            }
            catch (ClientResultException exception) when (ModelDocumentAnalyzer
                .IsResponseFormatRejection(exception))
            {
                if (jsonSchemaSupport.MarkRejected())
                {
                    _logger.LogWarning(exception,
                        (
                            "Deployment '{Deployment}' rejected a JSON "
                            + "schema response format. The "
                            + "case-preparation agents fall back to plain "
                            + "JSON output."
                        ),
                        ModelId);
                }
            }
        }

        // RunAsync<T> always sets a JSON schema response format, so the
        // fallback uses RunAsync with
        // plain JSON output and reads the answer through the same
        // AgentResponse<T>.
        var response = await agent.RunAsync(messages,
            session,
            new ChatClientAgentRunOptions(new ChatOptions
            {
                Instructions = PlainJsonInstructions<T>(),
                ResponseFormat = ChatResponseFormat.Json
            }),
            cancellationToken);

        return new AgentResponse<T>(response,
            AnswerFormat);
    }

    /// <summary>Added to the agent's own instructions when the deployment
    /// cannot be given the schema directly.</summary>
    private static string PlainJsonInstructions<T>()
        where T : class
    {
        var schema = ((ChatResponseFormatJson)ChatResponseFormat
            .ForJsonSchema<T>(AnswerFormat)).Schema;
        return $"Answer with one JSON object and nothing else. It must match this JSON schema: " +
            $"{schema?.GetRawText()}";
    }

    private static List<FunctionCallContent> PendingCalls(IList<ChatMessage> messages)
    {
        var answered = messages
            .SelectMany(message => message.Contents.OfType<FunctionResultContent>())
            .Select(result => result.CallId)
            .ToHashSet(StringComparer.Ordinal);

        return [.. messages
            .SelectMany(message => message.Contents.OfType<FunctionCallContent>())
            .Where(call => !answered.Contains(call.CallId))];
    }

    private static AgentOutcome<T> Read<T>(AgentResponse<T> response,
        string agentName)
        where T : class
    {
        try
        {
            return response.Result is { } value
                ? AgentOutcome<T>.Succeeded(value)
                : AgentOutcome<T>.Failed($"The {agentName.ToLowerInvariant()} returned an empty answer.");
        }
        catch (JsonException)
        {
            return AgentOutcome<T>.Failed($"The {agentName.ToLowerInvariant()}'s answer could not be " +
                $"read as its contract.");
        }
    }

    private static List<string> Bound(IEnumerable<string?>? observations) =>
        [.. (observations ?? [])
            .Where(observation => !string.IsNullOrWhiteSpace(observation))
            .Select(observation => observation!.Trim())
            .Select(observation => observation.Length <= MaximumObservationLength
                    ? observation : observation[
                        ..MaximumObservationLength
                    ])
            .Take(MaximumObservations)];

    private sealed record AgentOutcome<T>(T? Value,
        string? Problem)
        where T : class
    {
        public static AgentOutcome<T> Succeeded(T value) => new(value,
            null);

        public static AgentOutcome<T> Failed(string problem) => new(null,
            problem);
    }
}

/// <summary>What the document specialist answers with. The values come from the
/// analysis capability, not from here.</summary>
internal sealed class SpecialistReport
{
    [JsonPropertyName(
        "observations"
    )]
    [Description(
        (
            "Short observations about this one document that a reviewer "
            + "should notice."
        )
    )]
    public List<string>? Observations { get; set; }
}
