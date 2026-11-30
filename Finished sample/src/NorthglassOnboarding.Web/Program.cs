using System.Text.Json.Serialization;
using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Recovery;
using NorthglassOnboarding.Application.Rules;
using NorthglassOnboarding.Infrastructure;
using NorthglassOnboarding.Web.Background;
using NorthglassOnboarding.Web.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

// The onboarding application owns onboarding state, so it keeps its own
// database.
builder.Services.AddOnboardingInfrastructure(builder.Configuration.GetConnectionString("OnboardingDatabase")
    ?? throw new InvalidOperationException("Connection string 'OnboardingDatabase' is missing."));

// The model boundary. Nothing here is required for the application to start; it
// is only
// needed once an analysis actually runs.
builder.Services.AddOnboardingDocumentAnalysis(builder.Configuration);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OnboardingRuleEngine>();
builder.Services.AddScoped<CaseRuleEvaluator>();
builder.Services.AddScoped<OnboardingCaseService>();
builder.Services.AddScoped<CaseAnalysisService>();

// The model-callable capabilities, the review and recovery actions, and the
// caller they all run
// for. The demo has no sign-in, so in Development the "Acting as" selector
// stands in for it and
// keeps the chosen person in the session. Production resolves the caller from
// the authenticated
// principal; until then, outside Development nobody is identified and every
// action is refused.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddDistributedMemoryCache();
    builder.Services.AddSession(options =>
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
    });
    builder.Services.AddScoped<DemoCallerContext>();
    builder.Services.AddScoped<ICallerContext>(provider => provider
        .GetRequiredService<DemoCallerContext>());
}
else
{
    builder.Services.AddScoped<ICallerContext, UnidentifiedCallerContext>();
}
builder.Services.AddScoped<IOnboardingCapabilities, OnboardingCapabilities>();
builder.Services.AddOnboardingCapabilitySurface();

// The case-preparation coordinator. A reviewer chooses it explicitly; the
// deterministic analysis
// stays the default. Its agents act under their own identity, for the reviewer
// who started them,
// through the same capabilities a person uses. Runs execute out of band, like
// analysis.
builder.Services.AddScoped<OnboardingCapabilitiesFactory>();
builder.Services.AddOnboardingCasePreparation(builder.Configuration);
builder.Services.AddSingleton<CoordinatorRunSignals>();
builder.Services.AddScoped<CasePreparationService>();
builder.Services.AddHostedService<CoordinatorRunWorker>();

// Analysis runs out of band, so submitting a case never waits for a model.
builder.Services.AddHostedService<CaseAnalysisWorker>();

// Published work. The last approval writes a message to the outbox in the same
// transaction;
// the dispatcher delivers it afterwards, retrying with backoff, so nobody waits
// on the
// contractor registry.
builder.Services.AddSingleton(OutboxRetryPolicy.Default);
builder.Services.AddScoped<IOutboxMessageHandler, CreateContractorHandler>();
builder.Services.AddScoped<OutboxDispatcher>();
builder.Services.AddHostedService<OutboxDispatcherWorker>();

// Approvals. Which approvals a case needs, and how long they may wait, are
// business
// decisions, so they come from configuration.
builder.Services.AddSingleton((builder.Configuration.GetSection(ApprovalOptions.SectionName)
    .Get<ApprovalOptions>() ?? new ApprovalOptions()).Validate());
builder.Services.AddScoped<ApprovalRequester>();
builder.Services.AddScoped<ApprovalCallbackService>();
builder.Services.AddScoped<ApprovalDeadlineService>();
builder.Services.AddHostedService<ApprovalDeadlineWorker>();

// The explicit, recorded ways out of NeedsAttention.
builder.Services.AddScoped<CaseRecoveryService>();

// The approval platform simulator calls the application back over HTTP.
builder.Services.AddHttpClient();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

await app.Services.InitializeOnboardingDatabaseAsync();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();

    // Locally the demo runs over plain HTTP, so it needs no development
    // certificate.
    app.UseHttpsRedirection();
}

app.UseRouting();

if (app.Environment.IsDevelopment())
{
    app.UseSession();
}

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

// Production must authenticate the caller (a signature or a managed identity)
// before trusting this callback.
app.MapPost("/api/approvals/callback",
    async (ApprovalCallback callback,
        ApprovalCallbackService approvals,
        CancellationToken cancellationToken) =>
{
    ApprovalCallbackResult result;
    try
    {
        result = await approvals.HandleAsync(callback,
            cancellationToken);
    }
    catch (ConcurrentCaseUpdateException exception)
    {
        // The case kept changing while the callback was decided again. Nothing
        // was recorded, so the
        // platform can safely deliver the same callback again.
        return Results.Conflict(new { outcome = "Conflict", detail = exception.Message });
    }

    var body = new { outcome = result.Outcome.ToString(), detail = result
        .Detail };

    return result.Outcome switch
    {
        ApprovalCallbackOutcome.Applied or ApprovalCallbackOutcome.Duplicate =>
            Results.Ok(body),
        ApprovalCallbackOutcome.Stale => Results.Conflict(body),
        _ when result.CaseId is null => Results.NotFound(body),
        _ => Results.UnprocessableEntity(body)
    };
});

app.Run();
