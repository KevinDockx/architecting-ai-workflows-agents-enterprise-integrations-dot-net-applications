using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// Authority is enforced in application code, against the caller the host
/// supplied and the
/// case as it is stored. Refusals are recorded on the case, not just logged.
/// </summary>
public class CapabilityAuthorityTests
{
    [Fact]
    public async Task
        RecordAnalysisProposal_AddsACandidateFact_AndCannotChangeSubmittedValuesOrStatus()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                TestCallerContext.OperationsReviewer);
            var result = CapabilityCalls.Parse(await registry.InvokeAsync(
                CapabilityNames.RecordAnalysisProposal,
                CapabilityCalls.Arguments(caseId,
                    field: "DailyRate",
                    value: "1200")));

            Assert.Equal("Completed",
                result.GetProperty("outcome").GetString());
        }

        var after = await harness.ReloadAsync(caseId);

        // What a person submitted, the status and the version are exactly as
        // they were.
        Assert.Equal(before.AgreedRate,
            after.AgreedRate);
        Assert.Equal(before.ProposedRole,
            after.ProposedRole);
        Assert.Equal(before.StartDate,
            after.StartDate);
        Assert.Equal(before.EndDate,
            after.EndDate);
        Assert.Equal(before.Status,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Equal(before.Decisions.Count,
            after.Decisions.Count);

        // The only thing that changed is one more candidate fact, with its
        // source named.
        Assert.Equal(before.CandidateFacts.Count + 1,
            after.CandidateFacts.Count);
        var recorded = Assert.Single(after.CandidateFacts,
            fact => fact.Value == "1200");
        Assert.Equal(CandidateFactType.DailyRate,
            recorded.FactType);
    }

    [Fact]
    public async Task
        RecordAnalysisProposal_RecordsACapabilityCallByTheCaller_WithNoModel()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                TestCallerContext.OperationsReviewer);
            await registry.InvokeAsync(CapabilityNames.RecordAnalysisProposal,
                CapabilityCalls.Arguments(caseId,
                    field: "DailyRate",
                    value: "1200"));
        }

        var recorded = Assert.Single((await harness.ReloadAsync(caseId)).CandidateFacts,
            fact => fact.Value == "1200");

        // A person called the capability directly, so no model produced this
        // value.
        Assert.Equal(CandidateFactSource.CapabilityCall,
            recorded.Source);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            recorded.ProposedBy);
        Assert.Null(recorded.ModelId);
        Assert.Equal(harness.Time.GetUtcNow(),
            recorded.ProposedAt);
    }

    [Fact]
    public async Task
        RecordAnalysisProposal_OffersAModelNoWayToNameAStatusOrASubmittedValue()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);

        var function = Assert.Single(registry.Functions,
            candidate => candidate.Name == CapabilityNames
                .RecordAnalysisProposal);
        var parameters = function.JsonSchema.GetProperty("properties");

        Assert.Equal(["caseId", "documentType", "field", "value"],
            CapabilityCalls.PropertyNames(parameters));

        // The field a model may name is a candidate fact type, and nothing
        // else.
        var fields = parameters.GetProperty("field").GetProperty("enum").EnumerateArray()
            .Select(item => item.GetString());
        Assert.Equal(Enum.GetNames<CandidateFactType>(),
            fields);
    }

    [Theory]
    [InlineData(
        CallerRole.EngagementManager,
        CapabilityNames.RecordAnalysisProposal
    )]
    [InlineData(
        CallerRole.FinanceApprover,
        CapabilityNames.RecordAnalysisProposal
    )]
    [InlineData(
        CallerRole.FinanceApprover,
        CapabilityNames.RequestHumanReview
    )]
    public async Task
        AnUnauthorisedCaller_IsRejected_AndTheRejectionIsRecordedOnTheCase(CallerRole role,
            string capability)
    {
        var caller = role == CallerRole.EngagementManager ? TestCallerContext
            .EngagementManager : TestCallerContext.FinanceApprover;

        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        var readableRole = role == CallerRole.EngagementManager
            ? "engagement manager" : "finance approver";
        var expectedReason =
            $"The {readableRole} role may not use {capability}.";

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                caller);
            var result = CapabilityCalls.Parse(await registry.InvokeAsync(capability,
                CapabilityCalls.Arguments(caseId)));

            Assert.Equal("Rejected",
                result.GetProperty("outcome").GetString());
            Assert.False(result.TryGetProperty("value",
                out _));

            // The role reads as words, because people and models both see this
            // message.
            Assert.Equal(expectedReason,
                result.GetProperty("reason").GetString());
            Assert.DoesNotContain(role.ToString(),
                result.GetProperty("reason").GetString());
        }

        var after = await harness.ReloadAsync(caseId);

        // Nothing happened to the case...
        Assert.Equal(before.CandidateFacts.Count,
            after.CandidateFacts.Count);
        Assert.Equal(before.Decisions.Count,
            after.Decisions.Count);
        Assert.Equal(before.Status,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);

        // ...except that the attempt is on record.
        var attempt = Assert.Single(after.CapabilityAttempts);
        Assert.Equal(capability,
            attempt.Capability);
        Assert.Equal(CapabilityOutcome.Rejected,
            attempt.Outcome);
        Assert.Equal(caller.Name,
            attempt.CallerName);
        Assert.Equal(role,
            attempt.CallerRole);
        Assert.Equal(expectedReason,
            attempt.Detail);
    }

    [Fact]
    public async Task ACallWithNoCaller_IsRejected_AndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                caller: null);
            var result = CapabilityCalls.Parse(await registry.InvokeAsync(
                CapabilityNames.GetEngagementRequirements,
                CapabilityCalls.Arguments(caseId)));

            Assert.Equal("Rejected",
                result.GetProperty("outcome").GetString());
        }

        var attempt = Assert.Single((await harness.ReloadAsync(caseId)).CapabilityAttempts);
        Assert.Equal(CapabilityOutcome.Rejected,
            attempt.Outcome);
        Assert.Equal("unidentified caller",
            attempt.CallerName);
        Assert.Null(attempt.CallerRole);
    }

    [Fact]
    public async Task
        RecordAnalysisProposal_IsRejected_WhenTheCaseIsNotUnderAnalysisOrReview()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            caseId = (await harness.CreateService(context).SubmitAsync(TestRequests.ThreeDocumentRequest()))
                .Id;
        }

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                TestCallerContext.OperationsReviewer);
            var result = CapabilityCalls.Parse(await registry.InvokeAsync(
                CapabilityNames.RecordAnalysisProposal,
                CapabilityCalls.Arguments(caseId)));

            Assert.Equal("Rejected",
                result.GetProperty("outcome").GetString());
            Assert.Contains("Submitted",
                result.GetProperty("reason").GetString());
        }

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Empty(reloaded.CandidateFacts);
        Assert.Equal(CapabilityOutcome.Rejected,
            Assert.Single(reloaded.CapabilityAttempts).Outcome);
    }

    [Fact]
    public async Task
        RequestHumanReview_CreatesAPendingRequest_AndResolvesNothing()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                TestCallerContext.OperationsReviewer);
            var result = CapabilityCalls.Parse(await registry.InvokeAsync(CapabilityNames
                .RequestHumanReview,
                CapabilityCalls.Arguments(caseId,
                    reason: "Insurance ends before the engagement does.")));

            Assert.Equal("Pending",
                result.GetProperty("value").GetProperty("outcome").GetString());
        }

        var after = await harness.ReloadAsync(caseId);

        Assert.Equal(before.Status,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);

        var request = Assert.Single(after.Decisions);
        Assert.Equal(DecisionOutcome.Pending,
            request.Outcome);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            request.DecidedBy);
        Assert.Contains("Insurance ends before the engagement does.",
            request.Notes);
        Assert.DoesNotContain(after.Decisions,
            decision => decision.Outcome != DecisionOutcome.Pending);
    }
}
