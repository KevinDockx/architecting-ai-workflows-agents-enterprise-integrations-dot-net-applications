using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// Builds the same capabilities a person uses, acting as a caller the host
/// chose. The
/// case-preparation coordinator and its document specialist each get their own,
/// so every
/// attempt they make is recorded under their own name and checked against their
/// own role.
/// </summary>
public sealed class OnboardingCapabilitiesFactory(IOnboardingCaseRepository cases,
    IEngagementRepository engagements,
    IContractorRegistry contractors,
    Lazy<IDocumentAnalyzer> analyzer,
    CaseRuleEvaluator rules,
    TimeProvider timeProvider)
{
    public IOnboardingCapabilities ActingAs(Caller caller) =>
        new OnboardingCapabilities(cases,
            engagements,
            contractors,
            analyzer,
            rules,
            new FixedCallerContext(caller),
            timeProvider);
}
