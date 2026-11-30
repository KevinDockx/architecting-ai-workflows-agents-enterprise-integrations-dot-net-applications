using System.Text.Json;
using Microsoft.Extensions.AI;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// One fake model behind both agents and document analysis, so a coordinator
/// run is fully
/// deterministic. It tells the callers apart by the tools a request offers: the
/// coordinator is
/// offered the handoff, the document specialist is offered the analysis of its
/// one document, and
/// document analysis is offered nothing. The coordinator follows a script; the
/// specialist always
/// analyses its document and then reports one observation; analysis replies for
/// the mismatch case
/// unless the test gives it other replies.
/// </summary>
internal sealed class ScriptedAgents
{
    public const string HandOff = "HandOffToDocumentSpecialist";

    /// <summary>Text the fake puts in an extra field of every answer. It must
    /// never reach the database.</summary>
    public const string TranscriptMarker =
        "TRANSCRIPT-MARKER: thinking aloud about the case";

    public const string SpecialistObservation = (
        "The statement of work states the daily rate once as a figure "
        + "and once in words."
    );

    private readonly Func<int, IReadOnlyList<ChatMessage>,
        ChatMessage> _coordinator;
    private readonly Func<string, string> _analysis;

    /// <summary>Document analysis replies with <paramref name="analysis"/>, or
    /// for the mismatch case when it is null.</summary>
    public ScriptedAgents(Func<int, IReadOnlyList<ChatMessage>, ChatMessage> coordinatorTurn,
        Func<string, string>? analysis = null)
    {
        _coordinator = coordinatorTurn;
        _analysis = analysis ?? CannedAnalyses.ForMismatchCase();
        Model = new FakeChatClient(Respond);
    }

    public FakeChatClient Model { get; }

    public List<IReadOnlyList<ChatMessage>> CoordinatorConversations { get; } =
        [];

    public List<IReadOnlyList<string>> CoordinatorTools { get; } = [];

    public List<string?> CoordinatorInstructions { get; } = [];

    public List<IReadOnlyList<ChatMessage>> SpecialistConversations { get; } =
        [];

    public List<IReadOnlyList<string>> SpecialistTools { get; } = [];

    public List<string?> SpecialistInstructions { get; } = [];

    public List<IReadOnlyList<ChatMessage>> AnalyzerConversations { get; } = [];

    /// <summary>
    /// The ordinary run on the mismatch case: hand over the statement of work
    /// and the insurance
    /// certificate, read the engagement, then answer with <paramref
    /// name="package"/>.
    /// </summary>
    public static ScriptedAgents Ordinary(string package,
        Func<string, string>? analysis = null) =>
        new((turn,
            _) => turn switch
        {
            1 => HandOffCall("c1",
                DocumentType.StatementOfWork),
            2 => HandOffCall("c2",
                DocumentType.InsuranceCertificate),
            3 => Call("c3",
                "GetEngagementRequirements"),
            _ => Answer(package)
        },
            analysis);

    /// <summary>The package the ordinary run produces: the 950 rate, the
    /// insurance expiry, and a review request.</summary>
    public static string MismatchPackage() =>
        Package((
                "The statement of work quotes 950 against a submitted "
                + "850, above the engagement maximum of 900, and the "
                + "insurance ends before the engagement."
            ),
            "The statement of work rate exceeds the engagement maximum.",
            ("DailyRate", "950", "StatementOfWork"),
            ("InsuranceExpiryDate", "2026-12-31", "InsuranceCertificate"));

    public static ChatMessage Call(string callId,
        string name,
        IDictionary<string, object?>? arguments = null) =>
        new(ChatRole.Assistant,
            [new FunctionCallContent(callId,
                name,
                arguments)]);

    public static ChatMessage Calls(params FunctionCallContent[] calls) =>
        new(ChatRole.Assistant,
            [.. calls]);

    public static ChatMessage HandOffCall(string callId,
        DocumentType documentType) =>
        Call(callId,
            HandOff,
            new Dictionary<string, object?> { [
                "documentType"
            ] = documentType.ToString() });

    public static ChatMessage Answer(string json) => new(ChatRole.Assistant,
        json);

    public static string Package(string summary,
        string? humanReviewReason,
        params (string Field, string Value, string Source)[] facts) =>
        JsonSerializer.Serialize(new
        {
            summary,
            proposedFacts = facts.Select(fact => new { field = fact.Field, value = fact.Value,
                    sourceDocument = fact.Source }),
            openQuestions = new[] { "Which daily rate was agreed with the subcontractor?" },
            humanReviewReason,
            thoughts = TranscriptMarker
        });

    private ChatMessage Respond(IReadOnlyList<ChatMessage> conversation,
        ChatOptions? options)
    {
        List<string> tools = [.. options?.Tools?.Select(tool => tool.Name) ?? []];

        if (tools.Contains(HandOff))
        {
            CoordinatorConversations.Add(conversation);
            CoordinatorTools.Add(tools);
            CoordinatorInstructions.Add(options?.Instructions);
            return _coordinator(CoordinatorConversations.Count,
                conversation);
        }

        if (tools.Contains("AnalyzeSupportingDocument"))
        {
            SpecialistConversations.Add(conversation);
            SpecialistTools.Add(tools);
            SpecialistInstructions.Add(options?.Instructions);

            return conversation.Any(message => message.Contents.OfType<FunctionResultContent>()
                    .Any())
                ? Answer(JsonSerializer.Serialize(new { observations = new[] { SpecialistObservation },
                        thoughts = TranscriptMarker }))
                : Call("s1",
                    "AnalyzeSupportingDocument");
        }

        // Read every user message: with plain JSON output the analysis path
        // adds one of its own.
        AnalyzerConversations.Add(conversation);
        return new ChatMessage(ChatRole.Assistant,
            _analysis(string.Join(Environment.NewLine,
                conversation.Where(message => message.Role == ChatRole.User).Select(message => message
                    .Text))));
    }
}
