using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Infrastructure.Coordination;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// Some deployments refuse a JSON schema response format. Document analysis
/// falls back to plain
/// JSON when that happens; the agents must too, or every coordinator run would
/// fail there.
/// </summary>
public sealed class AgentStructuredOutputFallbackTests
{
    [Fact]
    public async Task
        WhenTheDeploymentRejectsAJsonSchema_TheStepIsRetriedWithoutIt_AndTheRunStillCompletes()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());
        var deployment = new RejectsJsonSchema(agents.Model);
        var logs = new CapturedLogs();
        using var loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(logs));

        Guid runId;
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                deployment,
                loggerFactory: loggerFactory);
            runId = (await service.StartAsync(caseId)).Id;
        }

        CoordinatorRunStatus status;
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateCasePreparationService(context,
                caller: null,
                deployment,
                loggerFactory: loggerFactory);
            status = await service.ExecuteAsync(caseId,
                runId);
        }

        Assert.Equal(CoordinatorRunStatus.Completed,
            status);

        // Only the very first agent step asked for a schema, and the deployment
        // rejected it.
        var agentRequests = deployment.Requests.Where(request => request.FromAnAgent).ToList();
        var rejected = Assert.Single(agentRequests,
            request => request.AskedForSchema);
        Assert.Same(agentRequests[
                0
            ],
            rejected);

        // The same step was retried once with plain JSON output and the schema
        // in the instructions.
        var retry = agentRequests[
            1
        ];
        Assert.True(retry.AskedForJson);
        Assert.False(retry.AskedForSchema);
        Assert.Equal(rejected.Messages,
            retry.Messages);
        Assert.StartsWith(rejected.Instructions,
            retry.Instructions,
            StringComparison.Ordinal);
        Assert.Contains("It must match this JSON schema",
            retry.Instructions,
            StringComparison.Ordinal);
        Assert.Contains("proposedFacts",
            retry.Instructions,
            StringComparison.Ordinal);

        // Every later step of either agent goes straight to plain JSON, with
        // its own schema spelled out.
        Assert.All(agentRequests.Skip(1),
            request =>
        {
            Assert.True(request.AskedForJson);
            Assert.False(request.AskedForSchema);
        });
        Assert.Contains(agentRequests,
            request => request.Instructions!.Contains("\"observations\"",
                StringComparison.Ordinal));

        // Logged once, however many steps followed.
        Assert.Single(logs.Messages,
            message => message.Contains("rejected a JSON schema response format",
                StringComparison.Ordinal));
        Assert.True(harness.JsonSchemaSupport.IsRejected);

        // And the package was validated and applied exactly as on the schema
        // path.
        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(2,
            after.CandidateFacts.Count);
        Assert.All(after.CandidateFacts,
            fact => Assert.Equal(
                CasePreparationPolicy.CoordinatorActingFor(OnboardingTestHarness.Reviewer).Name,
                fact.ProposedBy));
        Assert.Contains(after.CandidateFacts,
            fact => fact.FactType == CandidateFactType.DailyRate && fact.Value
                == "950");
    }

    /// <summary>A deployment that answers 400 to any request carrying a JSON
    /// schema response format.</summary>
    private sealed class RejectsJsonSchema(IChatClient model) : DelegatingChatClient(model)
    {
        public List<Request> Requests { get; } = [];

        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            List<ChatMessage> conversation = [.. messages];
            List<string> tools = [.. options?.Tools?.Select(tool => tool.Name) ?? []];
            var format = options?.ResponseFormat as ChatResponseFormatJson;

            var request = new Request(
                FromAnAgent: tools.Contains(ScriptedAgents.HandOff) || tools
                    .Contains("AnalyzeSupportingDocument"),
                AskedForJson: format is not null,
                AskedForSchema: format?.Schema is not null,
                options?.Instructions,
                [.. conversation.Select(message => $"{message.Role}: {message.Text}")]);
            Requests.Add(request);

            if (request.AskedForSchema)
            {
                throw new ClientResultException((
                        "Invalid parameter: 'response_format' of type "
                        + "'json_schema' is not supported with this model."
                    ),
                    new BadRequestResponse());
            }

            return base.GetResponseAsync(conversation,
                options,
                cancellationToken);
        }
    }

    private sealed record Request(bool FromAnAgent,
        bool AskedForJson,
        bool AskedForSchema,
        string? Instructions,
        IReadOnlyList<string> Messages);

    private sealed class BadRequestResponse : PipelineResponse
    {
        public override int Status => 400;

        public override string ReasonPhrase => "Bad Request";

        public override Stream? ContentStream { get; set; } =
            new MemoryStream();

        public override BinaryData Content => BinaryData.FromString("{}");

        protected override PipelineResponseHeaders HeadersCore =>
            throw new NotSupportedException();

        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => Content;

        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken =
            default) => new(Content);

        public override void Dispose()
        {
        }
    }

    private sealed class CapturedLogs : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Messages.Add(formatter(state,
                    exception));
            }
        }

        public void Dispose()
        {
        }
    }
}
