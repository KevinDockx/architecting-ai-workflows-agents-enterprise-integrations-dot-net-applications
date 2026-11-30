using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;
using NorthglassOnboarding.Infrastructure.Persistence;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The rules decide onboarding outcomes, so they are tested without a model
/// anywhere
/// near them.
/// </summary>
public class OnboardingRuleEngineTests
{
    private static readonly DateTimeOffset At = new(2026,
        10,
        2,
        9,
        0,
        0,
        TimeSpan.Zero);

    private static readonly Engagement HaldenRail =
        SeedData.CreateEngagements().Single(engagement => engagement.EngagementId == "ENG-4471");

    [Fact]
    public void RateAboveTheEngagementMaximum_RaisesAnException()
    {
        var onboardingCase = CaseWith(agreedRate: 950m);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var finding = Assert.Single(findings,
            candidate => candidate.RuleId == "RATE-MAXIMUM");
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
        Assert.Contains("950",
            finding.Description);
        Assert.Contains("900",
            finding.Description);
    }

    [Fact]
    public void ARateFoundInADocumentAboveTheMaximum_RaisesAnException()
    {
        var onboardingCase = CaseWith(agreedRate: 850m);
        Propose(onboardingCase,
            CandidateFactType.DailyRate,
            "950");

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var finding = Assert.Single(findings,
            candidate => candidate.RuleId == "RATE-MAXIMUM");
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
        Assert.Contains("supporting documents",
            finding.Description);
    }

    [Fact]
    public void InsuranceExpiringBeforeTheEngagementEnds_RaisesAnException()
    {
        var onboardingCase = CaseWith(agreedRate: 850m);
        Propose(onboardingCase,
            CandidateFactType.InsuranceExpiryDate,
            "2026-12-31",
            DocumentType.InsuranceCertificate);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var finding = Assert.Single(findings,
            candidate => candidate.RuleId == "INSURANCE-COVERAGE");
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
        Assert.Contains("2026-12-31",
            finding.Description);
        Assert.Contains("2027-03-31",
            finding.Description);
        Assert.Contains((
                "proposed by the model fake-analysis-model from "
                + "insurance-certificate.txt"
            ),
            finding.Description);
        Assert.DoesNotContain(findings,
            candidate => candidate.RuleId == "INSURANCE-UNCONFIRMED");
    }

    [Theory]
    [InlineData(
        "2027-03-31"
    )]
    [InlineData(
        "2027-06-30"
    )]
    public void AProposedExpiryDateOnOrAfterTheEngagementEnd_StillNeedsAReviewerToConfirmCover(string
        proposedExpiry)
    {
        var onboardingCase = CaseWith(agreedRate: 850m);
        Propose(onboardingCase,
            CandidateFactType.InsuranceExpiryDate,
            proposedExpiry,
            DocumentType.InsuranceCertificate);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        // A proposed date can never satisfy the rule. The reviewer sees it,
        // marked unconfirmed.
        var finding = Assert.Single(findings,
            candidate => candidate.RuleId.StartsWith("INSURANCE-",
                StringComparison.Ordinal));
        Assert.Equal("INSURANCE-UNCONFIRMED",
            finding.RuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
        Assert.Contains(proposedExpiry,
            finding.Description);
        Assert.Contains("2027-03-31",
            finding.Description);
        Assert.Contains((
                "proposed by the model fake-analysis-model from "
                + "insurance-certificate.txt"
            ),
            finding.Description);
        Assert.Contains("unconfirmed",
            finding.Description);

        // The model's date earns nothing: the outcome is the same as with no
        // date at all.
        var withoutModel = CaseWith(agreedRate: 850m);
        var unaided = Assert.Single(new OnboardingRuleEngine().Evaluate(withoutModel,
            HaldenRail),
            candidate => candidate.RuleId.StartsWith("INSURANCE-",
                StringComparison.Ordinal));
        Assert.Equal((unaided.RuleId, unaided.Severity),
            (finding.RuleId, finding.Severity));
    }

    [Fact]
    public void OneProposedDateBeforeTheEngagementEnd_WinsOverALaterOne()
    {
        var onboardingCase = CaseWith(agreedRate: 850m);
        Propose(onboardingCase,
            CandidateFactType.InsuranceExpiryDate,
            "2027-06-30",
            DocumentType.InsuranceCertificate);
        Propose(onboardingCase,
            CandidateFactType.InsuranceExpiryDate,
            "2026-12-31",
            DocumentType.StatementOfWork);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var finding = Assert.Single(findings,
            candidate => candidate.RuleId.StartsWith("INSURANCE-",
                StringComparison.Ordinal));
        Assert.Equal("INSURANCE-COVERAGE",
            finding.RuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
        Assert.Contains("2026-12-31",
            finding.Description);
        Assert.Contains("statement-of-work.txt",
            finding.Description);
    }

    [Fact]
    public void AMissingDocument_RaisesAnException()
    {
        var request = TestRequests.ThreeDocumentRequest() with
        {
            Documents = [new NewSupportingDocument("skills-profile.txt",
                DocumentType.SkillsProfile,
                "Twelve years of .NET delivery.")]
        };
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            request,
            TestCallerContext.EngagementManager.Name,
            At);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var documentFindings = findings.Where(finding => finding.RuleId == "DOC-REQUIRED").ToList();
        Assert.Equal(2,
            documentFindings.Count);
        Assert.Contains(documentFindings,
            finding => finding.Description.Contains("statement of work"));
        Assert.Contains(documentFindings,
            finding => finding.Description.Contains("insurance certificate"));
    }

    [Fact]
    public void TheRequesterOwningTheEngagement_RaisesAnException()
    {
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            TestRequests.ThreeDocumentRequest(),
            "Priya Raman (engagement manager)",
            At);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var finding = Assert.Single(findings,
            candidate => candidate.RuleId == "SEGREGATION-OF-DUTIES");
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
    }

    [Fact]
    public void TheRules_ProduceTheSameResultWithoutAnyModelInvolvement()
    {
        var withoutModel = CaseWith(agreedRate: 950m);

        var withModel = CaseWith(agreedRate: 950m);
        Propose(withModel,
            CandidateFactType.DailyRate,
            "950");
        Propose(withModel,
            CandidateFactType.InsuranceExpiryDate,
            "2027-06-30");
        Propose(withModel,
            CandidateFactType.ObservedInconsistency,
            "This rate looks fine to me.");

        var engine = new OnboardingRuleEngine();

        // The submitted rate breaks the rule on its own. What the model said
        // about it,
        // approvingly or otherwise, changes nothing.
        Assert.Equal(SubmittedRateFindings(engine.Evaluate(withoutModel,
            HaldenRail)),
            SubmittedRateFindings(engine.Evaluate(withModel,
                HaldenRail)));
        Assert.Single(SubmittedRateFindings(engine.Evaluate(withoutModel,
            HaldenRail)));

        // And the engine is deterministic: the same case evaluates to the same
        // findings.
        Assert.Equal(engine.Evaluate(withModel,
            HaldenRail).Select(finding => finding.Description),
            engine.Evaluate(withModel,
                HaldenRail).Select(finding => finding.Description));
    }

    private static List<string> SubmittedRateFindings(IReadOnlyList<RuleFinding> findings) =>
        [.. findings
            .Where(finding => finding.Description.StartsWith("The submitted daily rate",
                StringComparison.Ordinal))
            .Select(finding => finding.Description)];

    [Fact]
    public void WithoutAProposedExpiryDate_AReviewerMustConfirmCover()
    {
        var onboardingCase = CaseWith(agreedRate: 850m);

        var findings = new OnboardingRuleEngine().Evaluate(onboardingCase,
            HaldenRail);

        var finding = Assert.Single(findings,
            candidate => candidate.RuleId.StartsWith("INSURANCE-",
                StringComparison.Ordinal));
        Assert.Equal("INSURANCE-UNCONFIRMED",
            finding.RuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            finding.Severity);
        Assert.Contains("2027-03-31",
            finding.Description);
    }

    private static OnboardingCase CaseWith(decimal agreedRate)
    {
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            TestRequests.ThreeDocumentRequest(agreedRate),
            TestCallerContext.EngagementManager.Name,
            At);
        onboardingCase.BeginAnalysis(At);

        return onboardingCase;
    }

    private static void Propose(OnboardingCase onboardingCase,
        CandidateFactType factType,
        string value,
        DocumentType documentType = DocumentType.SkillsProfile) =>
        onboardingCase.RecordAnalysisResult(new AnalysisResultRecord($"{factType}:{value}",
            onboardingCase.Documents.Single(document => document.DocumentType == documentType).Id,
            onboardingCase.Version,
            "fake-analysis-model",
            At,
            [new ProposedFact(factType,
                value)],
            RejectionReason: null),
            At);
}
