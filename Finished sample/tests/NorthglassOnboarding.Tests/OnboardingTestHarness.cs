using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Recovery;
using NorthglassOnboarding.Application.Rules;
using NorthglassOnboarding.Infrastructure.Analysis;
using NorthglassOnboarding.Infrastructure.Approvals;
using NorthglassOnboarding.Infrastructure.Capabilities;
using NorthglassOnboarding.Infrastructure.Contractors;
using NorthglassOnboarding.Infrastructure.Coordination;
using NorthglassOnboarding.Infrastructure.Persistence;
using NorthglassOnboarding.Infrastructure.Reviewers;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// A throwaway SQLite database that lives only as long as its connection, so
/// every
/// test runs against the real EF Core mapping without touching a file on disk.
/// </summary>
internal sealed class OnboardingTestHarness : IAsyncDisposable
{
    public const string Reviewer = "Dana Okafor (operations)";

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<OnboardingDbContext> _options;

    private OnboardingTestHarness(SqliteConnection connection,
        DbContextOptions<OnboardingDbContext> options)
    {
        _connection = connection;
        _options = options;
        Time = new TestTimeProvider(new DateTimeOffset(2026,
            10,
            2,
            9,
            0,
            0,
            TimeSpan.Zero));
        ApprovalPlatform = new LocalApprovalGateway(Time);
    }

    public TestTimeProvider Time { get; }

    /// <summary>The approval platform simulator every service in this harness
    /// requests approvals from.</summary>
    public LocalApprovalGateway ApprovalPlatform { get; }

    public LocalReviewerDirectory Directory { get; } = new();

    /// <summary>The registry the rules look subcontractors up in.</summary>
    public LocalContractorRegistry Registry { get; } = new();

    /// <summary>The defaults: finance above 800, and a reminder, escalation and
    /// expiry after one, two and five days.</summary>
    public ApprovalOptions Approvals { get; } = new();

    public static async Task<OnboardingTestHarness> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<OnboardingDbContext>()
            .UseSqlite(connection,
                sqlite => sqlite.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .Options;

        var harness = new OnboardingTestHarness(connection,
            options);

        await using var context = harness.CreateContext();
        await OnboardingDatabaseInitializer.InitializeAsync(context);

        return harness;
    }

    public OnboardingDbContext CreateContext() => new(_options);

    /// <summary>A context whose commands pass through <paramref
    /// name="interceptors"/>, for simulating failures.</summary>
    public OnboardingDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<OnboardingDbContext>(_options).AddInterceptors(interceptors)
            .Options);

    /// <summary>The case service acting as the operations reviewer, the role
    /// that takes review decisions.</summary>
    public OnboardingCaseService CreateService(OnboardingDbContext context) =>
        CreateService(context,
            TestCallerContext.OperationsReviewer);

    /// <summary>The case service acting as <paramref name="caller"/>. Null
    /// means the host identified nobody.</summary>
    public OnboardingCaseService CreateService(OnboardingDbContext context,
        Caller? caller) =>
        new(new OnboardingCaseRepository(context),
            new EngagementRepository(context),
            new OutboxRepository(context),
            CreateApprovalRequester(context),
            CreateRuleEvaluator(context),
            new TestCallerContext(caller),
            Time);

    public ApprovalRequester CreateApprovalRequester(OnboardingDbContext context) =>
        new(new OnboardingCaseRepository(context),
            new EngagementRepository(context),
            Directory,
            ApprovalPlatform,
            Approvals);

    public ApprovalCallbackService CreateCallbackService(OnboardingDbContext context) =>
        new(new OnboardingCaseRepository(context),
            new OutboxRepository(context),
            Time);

    public ApprovalDeadlineService CreateDeadlineService(OnboardingDbContext context) =>
        new(new OnboardingCaseRepository(context),
            Directory,
            Time);

    public CaseRuleEvaluator CreateRuleEvaluator(OnboardingDbContext context) =>
        new(new EngagementRepository(context),
            Registry,
            new OnboardingRuleEngine());

    /// <summary>The real recovery service acting as <paramref name="caller"/>;
    /// handoffs reconcile against <paramref name="registry"/>.</summary>
    public CaseRecoveryService CreateRecoveryService(OnboardingDbContext context,
        Caller? caller,
        IContractorRegistry? registry = null) =>
        new(new OnboardingCaseRepository(context),
            new OutboxRepository(context),
            new TestCallerContext(caller),
            CreateRuleEvaluator(context),
            CreateApprovalRequester(context),
            registry ?? Registry,
            Time);

    /// <summary>The real dispatcher and contractor handler over one context, as
    /// one DI scope would wire them.</summary>
    public OutboxDispatcher CreateDispatcher(OnboardingDbContext context,
        IContractorRegistry registry) =>
        new(new OutboxRepository(context),
            [CreateContractorHandler(context,
                registry)],
            OutboxRetryPolicy.Default,
            Time);

    public CreateContractorHandler CreateContractorHandler(OnboardingDbContext context,
        IContractorRegistry registry) =>
        new(new OnboardingCaseRepository(context),
            registry,
            Time);

    public async Task<IReadOnlyList<OutboxMessage>> OutboxMessagesForAsync(Guid caseId)
    {
        await using var context = CreateContext();
        return await new OutboxRepository(context).ListByCorrelationIdAsync(caseId);
    }

    /// <summary>
    /// The real analyzer over a fake transport, so the structured-output path,
    /// the
    /// validation and the state transitions are all the production ones.
    /// </summary>
    public IDocumentAnalyzer CreateAnalyzer(IChatClient chatClient) =>
        new ModelDocumentAnalyzer(chatClient,
            Options.Create(new FoundryOptions { DeploymentName = "fake-analysis-model" }),
            Time,
            NullLogger<ModelDocumentAnalyzer>.Instance);

    public CaseAnalysisService CreateAnalysisService(OnboardingDbContext context,
        IChatClient chatClient) =>
        new(new OnboardingCaseRepository(context),
            CreateAnalyzer(chatClient),
            CreateRuleEvaluator(context),
            Time);

    /// <summary>Lets a test cancel a coordinator run the way the details page
    /// does.</summary>
    public CoordinatorRunSignals Signals { get; } = new();

    /// <summary>Whether the agents learned that the deployment rejects a JSON
    /// schema. A singleton in the application.</summary>
    internal AgentJsonSchemaSupport JsonSchemaSupport { get; } = new();

    /// <summary>The production chat pipeline around <paramref name="model"/>:
    /// function invocation, configured as the composition root configures
    /// it.</summary>
    public static IChatClient Pipeline(IChatClient model) =>
        new ChatClientBuilder(model).UseFunctionInvocation(configure: ModelPipeline
            .ConfigureFunctionInvocation).Build();

    /// <summary>
    /// The real case-preparation service and the real Agent Framework
    /// coordinator, over the real
    /// capabilities and database, with <paramref name="model"/> behind the
    /// production pipeline.
    /// </summary>
    public CasePreparationService CreateCasePreparationService(OnboardingDbContext context,
        Caller? caller,
        IChatClient model,
        bool includeGuardrailInstructions = true,
        ILoggerFactory? loggerFactory = null,
        IOnboardingCaseRepository? cases = null)
    {
        var pipeline = Pipeline(model);
        var coordinator = CreateCoordinator(context,
            pipeline,
            includeGuardrailInstructions,
            loggerFactory);
        return new CasePreparationService(cases ?? new OnboardingCaseRepository(context),
            new Lazy<ICasePreparationCoordinator>(() => coordinator),
            Signals,
            CreateRuleEvaluator(context),
            new TestCallerContext(caller),
            Time);
    }

    /// <summary>The same service with no Foundry settings at all, so building
    /// the chat client fails as it does in production.</summary>
    public CasePreparationService CreateUnconfiguredCasePreparationService(OnboardingDbContext context,
        Caller? caller) =>
        new(new OnboardingCaseRepository(context),
            new Lazy<ICasePreparationCoordinator>(() =>
                CreateCoordinator(context,
                    FoundryChatClientFactory.Create(new FoundryOptions()),
                    includeGuardrailInstructions: true)),
            Signals,
            CreateRuleEvaluator(context),
            new TestCallerContext(caller),
            Time);

    internal AgentCasePreparationCoordinator CreateCoordinator(OnboardingDbContext context,
        IChatClient pipeline,
        bool includeGuardrailInstructions,
        ILoggerFactory? loggerFactory = null) =>
        new(pipeline,
            new OnboardingCapabilitiesFactory(new OnboardingCaseRepository(context),
                new EngagementRepository(context),
                Registry,
                new Lazy<IDocumentAnalyzer>(() => CreateAnalyzer(pipeline)),
                CreateRuleEvaluator(context),
                Time),
            Options.Create(new CoordinatorOptions { IncludeGuardrailInstructions =
                    includeGuardrailInstructions }),
            Options.Create(new FoundryOptions { DeploymentName = FakeChatClient.ModelId }),
            JsonSchemaSupport,
            loggerFactory ?? NullLoggerFactory.Instance);

    /// <summary>A submitted case a reviewer took into review by hand, so
    /// nothing has been proposed for it yet.</summary>
    public async Task<Guid> CreateCaseInManualReviewAsync(SubmitOnboardingCaseRequest request)
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var caseId = (await CreateService(context,
            TestCallerContext.EngagementManager).SubmitAsync(request)).Id;
        await service.BeginReviewAsync(caseId);
        return caseId;
    }

    /// <summary>Every text value stored in any table, for checking what was and
    /// was not persisted.</summary>
    public async Task<IReadOnlyList<string>> ReadAllStoredTextAsync()
    {
        var tables = new List<string>();
        await using (var command = _connection.CreateCommand())
        {
            command.CommandText = (
                "SELECT name FROM sqlite_master WHERE type = 'table' AND "
                + "name NOT LIKE 'sqlite_%'"
            );
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var values = new List<string>();
        foreach (var table in tables)
        {
            await using var command = _connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\"";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                for (var column = 0; column < reader.FieldCount; column++)
                {
                    if (!reader.IsDBNull(column) && reader.GetValue(column) is string text)
                    {
                        values.Add(text);
                    }
                }
            }
        }

        return values;
    }

    /// <summary>
    /// The real capability surface over the real application code and database,
    /// acting as
    /// <paramref name="caller"/>. Document analysis goes to <paramref
    /// name="chatClient"/>,
    /// which defaults to the fake model replying for the mismatch case.
    /// </summary>
    public OnboardingCapabilityRegistry CreateCapabilityRegistry(OnboardingDbContext context,
        Caller? caller,
        IChatClient? chatClient = null) =>
        new(new OnboardingCapabilities(new OnboardingCaseRepository(context),
            new EngagementRepository(context),
            new LocalContractorRegistry(),
            new Lazy<IDocumentAnalyzer>(() => CreateAnalyzer(chatClient ?? new FakeChatClient(CannedAnalyses
                .ForMismatchCase()))),
            CreateRuleEvaluator(context),
            new TestCallerContext(caller),
            Time));

    /// <summary>
    /// Submits a case and runs the real analysis over the fake model, leaving
    /// it in NeedsReview.
    /// The fake model replies for the mismatch case unless <paramref
    /// name="replies"/> says otherwise.
    /// </summary>
    public async Task<Guid> CreateCaseInReviewAsync(SubmitOnboardingCaseRequest request,
        Func<string, string>? replies = null)
    {
        Guid caseId;

        await using (var context = CreateContext())
        {
            caseId = (await CreateService(context,
                TestCallerContext.EngagementManager).SubmitForAnalysisAsync(request)).Id;
        }

        await using (var context = CreateContext())
        {
            await CreateAnalysisService(context,
                new FakeChatClient(replies ?? CannedAnalyses.ForMismatchCase())).AnalyzeAsync(caseId);
        }

        return caseId;
    }

    /// <summary>A clean case whose review was accepted, so it waits for its
    /// approvals.</summary>
    public async Task<Guid> CreateCaseAwaitingApprovalAsync(SubmitOnboardingCaseRequest request)
    {
        var caseId = await CreateCaseInReviewAsync(request,
            CannedAnalyses.ForCleanCase());
        await ConfirmInsuranceAsync(caseId);
        await AcceptAsync(caseId);
        return caseId;
    }

    /// <summary>
    /// The reviewer checks the insurance certificate and resolves
    /// INSURANCE-UNCONFIRMED with what it
    /// says. A proposed expiry date never does this, so every clean case needs
    /// it before acceptance.
    /// </summary>
    public async Task ConfirmInsuranceAsync(Guid caseId)
    {
        var unconfirmed = (await ReloadAsync(caseId)).Exceptions.Single(e =>
            e.RuleId == InsuranceValidThroughEngagementRule.UnconfirmedRuleId
                && !e.IsResolved);

        await using var context = CreateContext();
        await CreateService(context).ResolveExceptionAsync(caseId,
            unconfirmed.Id,
            "Certificate checked: covers through 2027-06-30.");
    }

    /// <summary>A clean case, reviewed and approved by everyone it needs, so it
    /// is in Provisioning.</summary>
    public async Task<Guid> CreateCaseInProvisioningAsync(SubmitOnboardingCaseRequest request)
    {
        var caseId = await CreateCaseAwaitingApprovalAsync(request);

        foreach (var approval in (await ReloadAsync(caseId)).CurrentApprovals)
        {
            await CallbackAsync(caseId,
                approval.ExternalReference,
                ApprovalOutcome.Approved,
                approval.ApproverName);
        }

        return caseId;
    }

    /// <summary>A submitted case whose analysis could not run, so it needs
    /// attention.</summary>
    public async Task<Guid> CreateCaseWithAnalysisUnavailableAsync(SubmitOnboardingCaseRequest request)
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var caseId = (await CreateService(context,
            TestCallerContext.EngagementManager).SubmitForAnalysisAsync(request)).Id;
        await service.FlagForAttentionAsync(caseId,
            (
                "Document analysis is not configured: 'Foundry:Endpoint' "
                + "has no value."
            ));
        return caseId;
    }

    public async Task AcceptAsync(Guid caseId)
    {
        await using var context = CreateContext();
        await CreateService(context).AcceptAsync(caseId,
            "Documents match the form.");
    }

    /// <summary>Delivers one approval callback through the real callback
    /// service.</summary>
    public async Task<ApprovalCallbackResult> CallbackAsync(Guid caseId,
        string reference,
        ApprovalOutcome outcome,
        string decidedBy)
    {
        await using var context = CreateContext();
        return await CreateCallbackService(context).HandleAsync(new ApprovalCallback(reference,
            caseId,
            outcome,
            decidedBy,
            "Decided in a test."));
    }

    public async Task<OnboardingCase> ReloadAsync(Guid caseId)
    {
        await using var context = CreateContext();
        return await CreateService(context).FindCaseAsync(caseId)
            ?? throw new InvalidOperationException($"Case {caseId} disappeared.");
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
    }
}
