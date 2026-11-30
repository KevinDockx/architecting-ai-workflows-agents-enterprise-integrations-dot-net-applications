using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

public class OnboardingCaseTests
{
    private static readonly DateTimeOffset SubmittedAt = new(2026,
        10,
        2,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public void Accept_BeforeReviewHasStarted_IsRejected()
    {
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            TestRequests.ThreeDocumentRequest(),
            TestCallerContext.EngagementManager.Name,
            SubmittedAt);

        var exception = Assert.Throws<InvalidOnboardingTransitionException>(() => onboardingCase.Accept(
            "Dana Okafor (operations)",
            null,
            SubmittedAt));

        Assert.Equal(OnboardingStatus.Submitted,
            exception.Status);
        Assert.Equal(nameof(OnboardingCase.Accept),
            exception.Action);

        Assert.Equal(OnboardingStatus.Submitted,
            onboardingCase.Status);
        Assert.Equal(1,
            onboardingCase.Version);
        Assert.Empty(onboardingCase.Decisions);
    }

    [Fact]
    public void Reject_OnAClosedCase_IsRejected()
    {
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            TestRequests.ThreeDocumentRequest(),
            TestCallerContext.EngagementManager.Name,
            SubmittedAt);
        onboardingCase.Reject("Dana Okafor (operations)",
            "Rate exceeds the engagement maximum.",
            SubmittedAt);

        Assert.Equal(OnboardingStatus.Rejected,
            onboardingCase.Status);
        Assert.Equal(2,
            onboardingCase.Version);

        Assert.Throws<InvalidOnboardingTransitionException>(() => onboardingCase.Reject(
            "Dana Okafor (operations)",
            null,
            SubmittedAt));

        Assert.Equal(2,
            onboardingCase.Version);
        Assert.Single(onboardingCase.Decisions);
    }
}
