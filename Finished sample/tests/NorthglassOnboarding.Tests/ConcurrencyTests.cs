using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Infrastructure.Contractors;
using NorthglassOnboarding.Infrastructure.Persistence;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// Two writers on the same case, simulated deterministically: two contexts over
/// the same database,
/// where the losing writer reads the case before the winner saves. Its context
/// already holds that
/// copy, so it decides on it, exactly as a writer that read at the same moment
/// would.
/// </summary>
public class ConcurrencyTests
{
    [Fact]
    public async Task
        TwoCopiesOfTheFinalApproval_ApplyOnce_AndPublishOneHandoff()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var (engagement, finance) = await ApprovalsOfAsync(harness,
            caseId);
        await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);
        var versionBefore = (await harness.ReloadAsync(caseId)).Version;

        await using var first = harness.CreateContext();
        await using var second = harness.CreateContext();
        await ReadAsync(harness,
            first,
            caseId);
        await ReadAsync(harness,
            second,
            caseId);

        var firstResult = await harness.CreateCallbackService(first).HandleAsync(Approve(caseId,
            finance));
        var secondResult = await harness.CreateCallbackService(second).HandleAsync(Approve(caseId,
            finance));

        Assert.Equal(ApprovalCallbackOutcome.Applied,
            firstResult.Outcome);
        Assert.Equal(ApprovalCallbackOutcome.Duplicate,
            secondResult.Outcome);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Provisioning,
            reloaded.Status);
        Assert.Equal(versionBefore + 1,
            reloaded.Version);

        var callbacks = reloaded.ApprovalCallbacks.Where(c => c.ExternalReference == finance
            .ExternalReference).ToList();
        Assert.Equal(2,
            callbacks.Count);
        Assert.Single(callbacks,
            c => c.Outcome == ApprovalCallbackOutcome.Applied);
        Assert.Single(callbacks,
            c => c.Outcome == ApprovalCallbackOutcome.Duplicate);
        Assert.Single(reloaded.Decisions,
            d => d.DecisionType == DecisionType.FinanceApproval);
        Assert.Single(await harness.OutboxMessagesForAsync(caseId));
    }

    [Fact]
    public async Task
        TheTwoRequiredApprovals_ArrivingTogether_EndInProvisioning_WithOneHandoff()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var (engagement, finance) = await ApprovalsOfAsync(harness,
            caseId);
        var versionBefore = (await harness.ReloadAsync(caseId)).Version;

        await using var first = harness.CreateContext();
        await using var second = harness.CreateContext();
        await ReadAsync(harness,
            first,
            caseId);
        await ReadAsync(harness,
            second,
            caseId);

        var engagementResult = await harness.CreateCallbackService(first).HandleAsync(Approve(caseId,
            engagement));

        // Its own copy still shows the engagement approval pending, so it would
        // wait for it forever.
        // The save is refused, and the callback is decided again from the
        // stored case.
        var financeResult = await harness.CreateCallbackService(second).HandleAsync(Approve(caseId,
            finance));

        Assert.Equal(ApprovalCallbackOutcome.Applied,
            engagementResult.Outcome);
        Assert.Equal(ApprovalCallbackOutcome.Applied,
            financeResult.Outcome);
        Assert.Contains("Every required approval is in",
            financeResult.Detail);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Provisioning,
            reloaded.Status);
        Assert.Equal(versionBefore + 1,
            reloaded.Version);
        Assert.All(reloaded.CurrentApprovals,
            approval => Assert.Equal(ApprovalStatus.Approved,
                approval.Status));
        Assert.Single(await harness.OutboxMessagesForAsync(caseId));
    }

    [Fact]
    public async Task
        AnEvidenceOnlySave_TouchesTheCase_SoAStatusChangeFromAnOlderCopyIsRefused()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());

        await using var evidenceWriter = harness.CreateContext();
        await using var statusWriter = harness.CreateContext();
        var forEvidence = await ReadAsync(harness,
            evidenceWriter,
            caseId);
        var forStatus = await ReadAsync(harness,
            statusWriter,
            caseId);
        var versionBefore = forStatus.Version;

        // Only a child row is added. The case's own columns do not change.
        forEvidence.RecordCapabilityAttempt(CapabilityNames.GetEngagementRequirements,
            CapabilityEffect.Read,
            TestCallerContext.OperationsReviewer,
            CapabilityOutcome.Completed,
            "Read the engagement.",
            harness.Time.GetUtcNow());
        await evidenceWriter.SaveChangesAsync();

        forStatus.Reject(TestCallerContext.OperationsReviewer.Name,
            "Not needed after all.",
            harness.Time.GetUtcNow());
        await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() => statusWriter.SaveChangesAsync());

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Equal(versionBefore,
            reloaded.Version);
        Assert.Single(reloaded.CapabilityAttempts,
            attempt => attempt.Detail == "Read the engagement.");
    }

    [Fact]
    public async Task AStatusChange_IsDetected_ByAWriterThatOnlyAddsEvidence()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());

        await using var statusWriter = harness.CreateContext();
        await using var evidenceWriter = harness.CreateContext();
        var forStatus = await ReadAsync(harness,
            statusWriter,
            caseId);
        var forEvidence = await ReadAsync(harness,
            evidenceWriter,
            caseId);

        forStatus.Reject(TestCallerContext.OperationsReviewer.Name,
            "Not needed after all.",
            harness.Time.GetUtcNow());
        await statusWriter.SaveChangesAsync();

        forEvidence.RequestReview(TestCallerContext.EngagementManager.Name,
            "Please check the rate.",
            harness.Time.GetUtcNow());
        await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() => evidenceWriter.SaveChangesAsync());

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Rejected,
            reloaded.Status);
        Assert.DoesNotContain(reloaded.Decisions,
            decision => decision.Notes
                == "Review requested: Please check the rate.");
    }

    [Fact]
    public async Task TheDatabase_HoldsOneContractorHandoffPerCaseAndKey()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());

        await using var context = harness.CreateContext();
        var onboardingCase = await ReadAsync(harness,
            context,
            caseId);
        context.OutboxMessages.Add(ContractorHandoff.MessageFor(onboardingCase,
            harness.Time.GetUtcNow()));

        var conflict = await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() => context
            .SaveChangesAsync());
        Assert.Contains("already published the contractor handoff",
            conflict.Message);
        Assert.Single(await harness.OutboxMessagesForAsync(caseId));
    }

    [Fact]
    public async Task
        AReviewDecision_OnACaseSomeoneElseChanged_IsRefused_AndSavesNothing()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        await harness.ConfirmInsuranceAsync(caseId);

        await using var reviewer = harness.CreateContext();
        var service = harness.CreateService(reviewer);
        await service.FindCaseAsync(caseId);

        await using (var other = harness.CreateContext())
        {
            var onboardingCase = await ReadAsync(harness,
                other,
                caseId);
            onboardingCase.RequestReview(TestCallerContext.EngagementManager.Name,
                "Please check the rate first.",
                harness.Time.GetUtcNow());
            await other.SaveChangesAsync();
        }

        var refusal = await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() => service.AcceptAsync(
            caseId,
            "Looks fine."));
        Assert.Contains("changed by someone else",
            refusal.Message);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Empty(reloaded.Approvals);
        Assert.Contains(reloaded.Decisions,
            decision => decision.Notes
                == "Review requested: Please check the rate first.");
    }

    [Fact]
    public async Task
        Analysis_OffersItsResultsAgain_WhenTheCaseChangedMeanwhile_WithoutAskingTheModelAgain()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            caseId = (await harness.CreateService(context,
                TestCallerContext.EngagementManager)
                .SubmitForAnalysisAsync(TestRequests.AlreadyRegisteredSubcontractorRequest())).Id;
        }

        var model = new FakeChatClient(CannedAnalyses.ForMismatchCase());
        await using var analysisContext = harness.CreateContext();

        // While the model is working, a person asks for a review: evidence
        // only, but it changes the case.
        var cases = new RacingCaseRepository(new OnboardingCaseRepository(analysisContext),
            async () =>
        {
            await using var other = harness.CreateContext();
            var onboardingCase = await ReadAsync(harness,
                other,
                caseId);
            onboardingCase.RequestReview(TestCallerContext.OperationsReviewer.Name,
                "Please look at the rate.",
                harness.Time.GetUtcNow());
            await other.SaveChangesAsync();
        });
        var analysis = new CaseAnalysisService(cases,
            harness.CreateAnalyzer(model),
            harness.CreateRuleEvaluator(analysisContext),
            harness.Time);

        var summary = await analysis.AnalyzeAsync(caseId);

        Assert.Equal(2,
            cases.SaveAttempts);
        Assert.Equal(OnboardingStatus.NeedsReview,
            summary.Status);
        Assert.Equal(3,
            summary.Applied);
        Assert.Equal(3,
            model.CallCount);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Equal(3,
            reloaded.AnalysisRuns.Count);
        Assert.Contains(reloaded.Decisions,
            decision => decision.Notes
                == "Review requested: Please look at the rate.");
    }

    [Fact]
    public async Task
        Analysis_ThatKeepsConflicting_StopsInNeedsAttention_WithoutAskingTheModelAgain()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await SubmitForAnalysisAsync(harness);

        var model = new FakeChatClient(CannedAnalyses.ForMismatchCase());
        await using var analysisContext = harness.CreateContext();

        // Every time the results are about to be saved, someone else saves the
        // case first.
        var cases = new RacingCaseRepository(new OnboardingCaseRepository(analysisContext),
            () => RequestReviewElsewhereAsync(harness,
                caseId),
            races: CaseConcurrency.MaxAttempts);
        var analysis = new CaseAnalysisService(cases,
            harness.CreateAnalyzer(model),
            harness.CreateRuleEvaluator(analysisContext),
            harness.Time);

        var summary = await analysis.AnalyzeAsync(caseId);

        // One model call per document, three applications that lost, and one
        // save that stopped the case.
        Assert.Equal(3,
            model.CallCount);
        Assert.Equal(CaseConcurrency.MaxAttempts + 1,
            cases.SaveAttempts);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            summary.Status);
        Assert.Equal(0,
            summary.Applied);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            reloaded.Status);
        Assert.Equal(AttentionReason.AnalysisUnavailable,
            reloaded.AttentionReason);
        Assert.Empty(reloaded.AnalysisRuns);
        Assert.Empty(reloaded.CandidateFacts);
        var stopped = Assert.Single(reloaded.Exceptions);
        Assert.Equal(OnboardingCase.AnalysisUnavailableRuleId,
            stopped.RuleId);
        Assert.Equal(CaseAnalysisService.ResultsNotSavedReason,
            stopped.Description);
        Assert.Equal(CaseConcurrency.MaxAttempts,
            reloaded.Decisions.Count(decision => decision.Notes
                == "Review requested: Please look at the rate."));
    }

    [Fact]
    public async Task
        Analysis_ThatCannotEvenBeStopped_Fails_WithoutAskingTheModelAgain_AndIsStoppedLater()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await SubmitForAnalysisAsync(harness);

        var model = new FakeChatClient(CannedAnalyses.ForMismatchCase());
        await using (var analysisContext = harness.CreateContext())
        {
            var cases = new RacingCaseRepository(new OnboardingCaseRepository(analysisContext),
                () => RequestReviewElsewhereAsync(harness,
                    caseId),
                races: 2 * CaseConcurrency.MaxAttempts);
            var analysis = new CaseAnalysisService(cases,
                harness.CreateAnalyzer(model),
                harness.CreateRuleEvaluator(analysisContext),
                harness.Time);

            await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() => analysis.AnalyzeAsync(caseId));
            Assert.Equal(2 * CaseConcurrency.MaxAttempts,
                cases.SaveAttempts);
        }

        Assert.Equal(3,
            model.CallCount);
        Assert.Equal(OnboardingStatus.Analyzing,
            (await harness.ReloadAsync(caseId)).Status);

        // What the background service does on its next tick: it stops the case,
        // and nothing reaches the model.
        await using (var context = harness.CreateContext())
        {
            await harness.CreateService(context).FlagForAttentionAsync(caseId,
                CaseAnalysisService.ResultsNotSavedReason);
        }

        Assert.Equal(3,
            model.CallCount);
        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            reloaded.Status);
        Assert.Equal(AttentionReason.AnalysisUnavailable,
            reloaded.AttentionReason);
    }

    [Fact]
    public async Task
        ADocumentAnalysisCall_ThatConflicts_KeepsItsResult_AndRecordsTheAttemptOnTheStoredCase()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());

        var model = new FakeChatClient(CannedAnalyses.ForMismatchCase());
        await using var capabilityContext = harness.CreateContext();
        var cases = new RacingCaseRepository(new OnboardingCaseRepository(capabilityContext),
            () => RequestReviewElsewhereAsync(harness,
                caseId));
        var capabilities = new OnboardingCapabilities(cases,
            new EngagementRepository(capabilityContext),
            new LocalContractorRegistry(),
            new Lazy<IDocumentAnalyzer>(() => harness.CreateAnalyzer(model)),
            harness.CreateRuleEvaluator(capabilityContext),
            new TestCallerContext(TestCallerContext.OperationsReviewer),
            harness.Time);

        var result = await capabilities.AnalyzeSupportingDocumentAsync(caseId,
            DocumentType.StatementOfWork);

        Assert.Equal(CapabilityOutcome.Completed,
            result.Outcome);
        Assert.Contains(result.Value!.ProposedValues,
            value => value.FactType == CandidateFactType.DailyRate && value
                .Value == "950");
        Assert.Equal(1,
            model.CallCount);
        Assert.Equal(2,
            cases.SaveAttempts);

        var reloaded = await harness.ReloadAsync(caseId);
        var attempt = Assert.Single(reloaded.CapabilityAttempts);
        Assert.Equal(CapabilityNames.AnalyzeSupportingDocument,
            attempt.Capability);
        Assert.Equal(CapabilityOutcome.Completed,
            attempt.Outcome);
        Assert.Contains(reloaded.Decisions,
            decision => decision.Notes
                == "Review requested: Please look at the rate.");
    }

    [Fact]
    public async Task AnApprovalThatWinsTheRace_IsNotUndoneByTheDeadlineCheck()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var (engagement, finance) = await ApprovalsOfAsync(harness,
            caseId);
        harness.Time.Advance(harness.Approvals.ExpireAfter);

        await using var deadlineContext = harness.CreateContext();

        // The deadline check has found both approvals overdue and is about to
        // save their expiry when
        // both answers arrive.
        var cases = new RacingCaseRepository(new OnboardingCaseRepository(deadlineContext),
            async () =>
        {
            await harness.CallbackAsync(caseId,
                engagement.ExternalReference,
                ApprovalOutcome.Approved,
                engagement.ApproverName);
            await harness.CallbackAsync(caseId,
                finance.ExternalReference,
                ApprovalOutcome.Approved,
                finance.ApproverName);
        });

        var events = await new ApprovalDeadlineService(cases,
            harness.Directory,
            harness.Time).CheckAsync();

        Assert.Equal(1,
            cases.SaveAttempts);
        Assert.Empty(events);
        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Provisioning,
            reloaded.Status);
        Assert.Empty(reloaded.ApprovalFollowUps);
        Assert.Single(await harness.OutboxMessagesForAsync(caseId));
    }

    [Fact]
    public async Task
        AHandoffThatConflicts_SavesNothing_AndTheRetryReconcilesInsteadOfCreatingTwice()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var finance = (await harness.ReloadAsync(caseId)).Approvals.Single(a => a
            .DecisionType == DecisionType.FinanceApproval);
        var messageId = Assert.Single(await harness.OutboxMessagesForAsync(caseId)).Id;

        await using (var dispatcherContext = harness.CreateContext())
        {
            await ReadAsync(harness,
                dispatcherContext,
                caseId);

            // A copy of the last approval arrives while the handler is talking
            // to the registry.
            await harness.CallbackAsync(caseId,
                finance.ExternalReference,
                ApprovalOutcome.Approved,
                finance.ApproverName);

            await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() => harness.CreateDispatcher(
                dispatcherContext,
                registry).DispatchAsync(messageId));
        }

        var pending = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(OutboxMessageState.Pending,
            pending.State);
        Assert.Equal(OnboardingStatus.Provisioning,
            (await harness.ReloadAsync(caseId)).Status);

        await using (var retryContext = harness.CreateContext())
        {
            await harness.CreateDispatcher(retryContext,
                registry).DispatchAsync(messageId);
        }

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Completed,
            reloaded.Status);
        Assert.Single(registry.CreatedContractors);
        Assert.Equal(HandoffOutcome.Reconciled,
            Assert.Single(reloaded.HandoffAttempts).Outcome);
    }

    private static ApprovalCallback Approve(Guid caseId,
        CaseApproval approval) =>
        new(approval.ExternalReference,
            caseId,
            ApprovalOutcome.Approved,
            approval.ApproverName,
            "Decided in a test.");

    private static async Task<Guid> SubmitForAnalysisAsync(OnboardingTestHarness harness)
    {
        await using var context = harness.CreateContext();
        return (await harness.CreateService(context,
            TestCallerContext.EngagementManager)
            .SubmitForAnalysisAsync(TestRequests.ThreeDocumentRequest())).Id;
    }

    /// <summary>Another writer: a person asks for a review, which is evidence
    /// only but still saves the case.</summary>
    private static async Task RequestReviewElsewhereAsync(OnboardingTestHarness harness,
        Guid caseId)
    {
        await using var other = harness.CreateContext();
        var onboardingCase = await ReadAsync(harness,
            other,
            caseId);
        onboardingCase.RequestReview(TestCallerContext.OperationsReviewer.Name,
            "Please look at the rate.",
            harness.Time.GetUtcNow());
        await other.SaveChangesAsync();
    }

    /// <summary>Loads the case into <paramref name="context"/>, which keeps
    /// that copy for the rest of its unit of work.</summary>
    private static async Task<OnboardingCase> ReadAsync(OnboardingTestHarness harness,
        OnboardingDbContext context,
        Guid caseId) =>
        await harness.CreateService(context).FindCaseAsync(caseId)
            ?? throw new InvalidOperationException($"Case {caseId} disappeared.");

    private static async Task<(CaseApproval Engagement, CaseApproval Finance)>
        ApprovalsOfAsync(OnboardingTestHarness harness,
            Guid caseId)
    {
        var approvals = (await harness.ReloadAsync(caseId)).CurrentApprovals;
        return (approvals.Single(a => a.DecisionType == DecisionType.EngagementApproval),
                approvals.Single(a => a.DecisionType == DecisionType.FinanceApproval));
    }
}
