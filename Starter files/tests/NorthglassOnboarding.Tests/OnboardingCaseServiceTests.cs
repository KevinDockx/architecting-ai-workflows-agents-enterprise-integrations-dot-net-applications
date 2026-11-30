using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Onboarding;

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
            await harness.CreateService(reviewContext).BeginReviewAsync(caseId,
                "Dana Okafor (operations)");
        }

        await using (var decisionContext = harness.CreateContext())
        {
            harness.Time.Advance(TimeSpan.FromHours(1));
            await harness.CreateService(decisionContext).AcceptAsync(caseId,
                "Dana Okafor (operations)",
                "Documents match the form.");
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        Assert.Equal(OnboardingStatus.Completed,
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
