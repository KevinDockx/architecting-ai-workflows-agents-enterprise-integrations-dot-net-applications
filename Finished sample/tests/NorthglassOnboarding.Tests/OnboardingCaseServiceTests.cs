using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Tests;

public class OnboardingCaseServiceTests
{
    [Fact]
    public async Task SubmitAsync_StoresTheCaseAndItsThreeDocuments()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var writeContext = harness.CreateContext())
        {
            var service = harness.CreateService(writeContext);
            var submitted = await service.SubmitAsync(TestRequests.ThreeDocumentRequest());
            caseId = submitted.Id;
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        Assert.Equal("ONB-2026-0001",
            reloaded.Reference);
        Assert.Equal(OnboardingStatus.Submitted,
            reloaded.Status);
        Assert.Equal(1,
            reloaded.Version);
        Assert.Equal("Ida Fernqvist",
            reloaded.SubcontractorFullName);
        Assert.Equal(850m,
            reloaded.AgreedRate);
        Assert.Equal(new DateOnly(2026,
            11,
            2),
            reloaded.StartDate);
        Assert.Empty(reloaded.Decisions);

        Assert.Equal(3,
            reloaded.Documents.Count);
        Assert.Equal([DocumentType.SkillsProfile, DocumentType.StatementOfWork,
                DocumentType.InsuranceCertificate],
            reloaded.Documents.OrderBy(document => document.DocumentType).Select(document => document
                .DocumentType));
        Assert.Equal("Daily rate: EUR 850.",
            reloaded.Documents.Single(document => document.DocumentType == DocumentType
                    .StatementOfWork).TextContent);
    }

    [Fact]
    public async Task EveryStateChange_IncrementsTheVersion()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var writeContext = harness.CreateContext())
        {
            caseId = (await harness.CreateService(writeContext).SubmitAsync(TestRequests
                .ThreeDocumentRequest())).Id;
        }

        await using (var reviewContext = harness.CreateContext())
        {
            harness.Time.Advance(TimeSpan.FromHours(1));
            await harness.CreateService(reviewContext).BeginReviewAsync(caseId);
        }

        // Starting a review runs the rules, so the certificate has to be
        // confirmed before accepting.
        // Resolving an exception is not a state change, so the version does not
        // move.
        await harness.ConfirmInsuranceAsync(caseId);

        await using (var decisionContext = harness.CreateContext())
        {
            harness.Time.Advance(TimeSpan.FromHours(1));
            await harness.CreateService(decisionContext).AcceptAsync(caseId,
                "Documents match the form.");
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        // A review is not an approval: an accepted review now waits for its
        // approvals.
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);
        Assert.Equal(3,
            reloaded.Version);
        Assert.Equal(new DateTimeOffset(2026,
            10,
            2,
            11,
            0,
            0,
            TimeSpan.Zero),
            reloaded.UpdatedAt);

        var decisions = reloaded.Decisions.OrderBy(decision => decision.DecidedAt).ToList();
        Assert.Equal(2,
            decisions.Count);
        Assert.Equal(DecisionOutcome.Pending,
            decisions[
                0
            ].Outcome);
        Assert.Equal(DecisionOutcome.Accepted,
            decisions[
                1
            ].Outcome);
        Assert.All(decisions,
            decision => Assert.Equal(DecisionType.Review,
                decision.DecisionType));
    }

    [Fact]
    public async Task BeginReviewAsync_RunsTheSameRulesAsAnalysis()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateService(context);
            caseId = (await service.SubmitAsync(TestRequests.AlreadyRegisteredSubcontractorRequest())).Id;
            await service.BeginReviewAsync(caseId);
        }

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);

        // The same evaluator analysis and Review manually use, so the findings
        // are the same.
        await using (var context = harness.CreateContext())
        {
            var expected = (await harness.CreateRuleEvaluator(context).EvaluateAsync(reloaded))
                .Select(finding => finding.RuleId)
                .Order();
            Assert.Equal(expected,
                reloaded.Exceptions.Select(caseException => caseException.RuleId).Order());
        }

        var insurance = Assert.Single(reloaded.Exceptions,
            caseException =>
            caseException.RuleId == InsuranceValidThroughEngagementRule
                .UnconfirmedRuleId);
        Assert.True(insurance.IsOpenAndBlocking);
        var registered = Assert.Single(reloaded.Exceptions,
            caseException => caseException.RuleId == "ALREADY-REGISTERED");
        Assert.True(registered.IsOpenAndBlocking);

        // Skipping the model no longer skips the gate: the review cannot be
        // accepted past them.
        await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        Assert.Equal(OnboardingStatus.NeedsReview,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task ListCasesAsync_ReturnsTheNewestCaseFirst()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        await using (var writeContext = harness.CreateContext())
        {
            var service = harness.CreateService(writeContext);
            await service.SubmitAsync(TestRequests.ThreeDocumentRequest());
            harness.Time.Advance(TimeSpan.FromHours(2));
            await service.SubmitAsync(TestRequests.ThreeDocumentRequest(900m));
        }

        await using var readContext = harness.CreateContext();
        var cases = await harness.CreateService(readContext).ListCasesAsync();

        Assert.Equal(["ONB-2026-0002", "ONB-2026-0001"],
            cases.Select(onboardingCase => onboardingCase.Reference));
    }

    [Fact]
    public async Task SubmitAsync_RejectsAnUnknownEngagement()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();
        var service = harness.CreateService(context);

        var request = TestRequests.ThreeDocumentRequest() with { EngagementId =
            "ENG-0000" };

        await Assert.ThrowsAsync<ArgumentException>(() => service.SubmitAsync(request));
        Assert.Equal(0,
            await context.OnboardingCases.CountAsync());
    }

    [Fact]
    public async Task Submitting_RecordsTheCallerAsTheRequester()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid managerCase;
        Guid financeCase;
        await using (var context = harness.CreateContext())
        {
            managerCase = (await harness.CreateService(context,
                TestCallerContext.EngagementManager)
                .SubmitAsync(TestRequests.ThreeDocumentRequest())).Id;
            financeCase = (await harness.CreateService(context,
                TestCallerContext.FinanceApprover)
                .SubmitForAnalysisAsync(TestRequests.ThreeDocumentRequest())).Id;
        }

        Assert.Equal(TestCallerContext.EngagementManager.Name,
            (await harness.ReloadAsync(managerCase)).CreatedBy);
        Assert.Equal(TestCallerContext.FinanceApprover.Name,
            (await harness.ReloadAsync(financeCase)).CreatedBy);
    }

    [Fact]
    public void TheSubmissionRequest_HasNoFieldThatCanNameTheRequester()
    {
        // The requester comes from the caller context. A request that could
        // carry a name would let
        // whoever submits choose their own requester, and defeat the
        // requester-is-not-approver rule.
        Assert.Equal([
                "AgreedRate", "Documents", "EndDate", "EngagementId",
                    "ProposedRole", "StartDate",
                "SubcontractorCompanyName", "SubcontractorEmail",
                    "SubcontractorFullName"
            ],
            typeof(SubmitOnboardingCaseRequest).GetProperties().Select(property => property.Name).Order());
    }

    [Fact]
    public async Task
        Submitting_WithNoIdentifiedCaller_IsRefusedAndStoresNothing()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();
        var service = harness.CreateService(context,
            caller: null);

        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => service
            .SubmitAsync(TestRequests.ThreeDocumentRequest()));
        Assert.Contains("No caller was identified",
            refusal.Message);
        await Assert.ThrowsAsync<DecisionRefusedException>(() => service.SubmitForAnalysisAsync(TestRequests
            .ThreeDocumentRequest()));

        Assert.Equal(0,
            await context.OnboardingCases.CountAsync());
    }

    [Fact]
    public async Task TheCasePreparationAgent_CannotSubmitARequest()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();
        var agent = CasePreparationPolicy.CoordinatorActingFor(OnboardingTestHarness.Reviewer);

        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness
            .CreateService(context,
            agent).SubmitAsync(TestRequests.ThreeDocumentRequest()));

        Assert.Contains("is an agent, not a person",
            refusal.Message);
        Assert.Equal(0,
            await context.OnboardingCases.CountAsync());
    }

    [Fact]
    public async Task
        TheEngagementOwnerSubmitting_IsCaughtBySegregationOfDuties()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var engagementOwner = new Caller("Priya Raman (engagement manager)",
            CallerRole.EngagementManager);

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            caseId = (await harness.CreateService(context,
                engagementOwner).SubmitAsync(TestRequests.ThreeDocumentRequest())).Id;
            await harness.CreateService(context).BeginReviewAsync(caseId);
        }

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(engagementOwner.Name,
            reloaded.CreatedBy);
        Assert.Contains(reloaded.Exceptions,
            caseException => caseException.RuleId == "SEGREGATION-OF-DUTIES");
    }

    [Fact]
    public async Task SeededEngagementsArePresent()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();

        var engagements = await harness.CreateService(context).ListEngagementsAsync();

        Assert.Equal(3,
            engagements.Count);
        Assert.Equal(["ENG-4471", "ENG-5120", "ENG-6033"],
            engagements.Select(engagement => engagement.EngagementId));

        var haldenRail = engagements.Single(engagement => engagement.EngagementId == "ENG-4471");
        Assert.Equal("Halden Rail",
            haldenRail.ClientName);
        Assert.Equal("Senior .NET Engineer",
            haldenRail.AllowedRole);
        Assert.Equal(900m,
            haldenRail.MaximumRate);
        Assert.Equal(new DateOnly(2027,
            3,
            31),
            haldenRail.EngagementEndDate);
    }
}
