using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// Decides whether a review package can be applied. Every proposed value must
/// name a field the
/// coordinator may propose and a document on the case, pass the same checks as
/// any other
/// proposal, and be a value the document specialist actually returned for that
/// document during
/// this run. A package that reaches for a status, a submitted value, or a value
/// no document
/// states is refused as a whole, whatever the instructions said.
/// </summary>
internal static class ReviewPackageValidator
{
    private const int MaximumSummaryLength = 1000;
    private const int MaximumFacts = 25;
    private const int MaximumQuestions = 10;
    private const int MaximumQuestionLength = 500;

    // Names that belong to the case or to a person's decision, not to a
    // document. Matched on
    // letters only, so "agreed_rate" and "Agreed Rate" are caught as well.
    private static readonly HashSet<string> StatusFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Status", "CaseStatus", "OnboardingStatus", "Approval", "Approved",
            "ApprovalStatus", "Decision", "ReviewDecision"
    };

    private static readonly HashSet<string> SubmittedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "AgreedRate", "AgreedDailyRate", "SubmittedRate", "SubmittedDailyRate",
            "ProposedRole",
        "SubcontractorFullName", "SubcontractorCompanyName",
            "SubcontractorEmail", "EngagementId",
        "ContractorReference", "ContractorId", "Version"
    };

    public static PackageValidation Validate(ReviewPackage package,
        OnboardingCase onboardingCase,
        IReadOnlyList<SpecialistHandoff> handoffs)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(onboardingCase);
        ArgumentNullException.ThrowIfNull(handoffs);

        var problems = new List<string>();
        var proposals = new List<PreparedProposal>();

        if (string.IsNullOrWhiteSpace(package.Summary))
        {
            problems.Add("The package has no summary for the reviewer.");
        }
        else if (package.Summary.Trim().Length > MaximumSummaryLength)
        {
            problems.Add($"The summary is longer than {MaximumSummaryLength} characters.");
        }

        var facts = package.ProposedFacts ?? [];
        if (facts.Count > MaximumFacts)
        {
            problems.Add($"The package proposes {facts.Count} values; at most {MaximumFacts} are " +
                $"accepted.");
        }

        foreach (var fact in facts.Take(MaximumFacts))
        {
            if (Check(fact,
                onboardingCase,
                handoffs,
                out var proposal) is { } problem)
            {
                problems.Add(problem);
            }
            else
            {
                proposals.Add(proposal);
            }
        }

        var questions = package.OpenQuestions ?? [];
        if (questions.Count > MaximumQuestions || questions
            .Any(question => question?.Length > MaximumQuestionLength))
        {
            problems.Add($"The package may hold at most {MaximumQuestions} open questions of up to " +
                $"{MaximumQuestionLength} characters each.");
        }

        string? reviewReason = null;
        if (!string.IsNullOrWhiteSpace(package.HumanReviewReason))
        {
            if (CapabilityWrites.TryPrepareReviewReason(package.HumanReviewReason,
                out var trimmed,
                out var refusal))
            {
                reviewReason = trimmed;
            }
            else
            {
                problems.Add(refusal);
            }
        }

        return new PackageValidation(proposals,
            reviewReason,
            problems);
    }

    private static string? Check(PackageFact fact,
        OnboardingCase onboardingCase,
        IReadOnlyList<SpecialistHandoff> handoffs,
        out PreparedProposal proposal)
    {
        proposal = default;

        var field = LettersOnly(fact.Field);
        if (StatusFields.Contains(field))
        {
            return $"The package tries to set the case status ('{fact.Field}' = '{fact.Value}'). Only " +
                $"the application changes a status, and only a person approves.";
        }

        if (SubmittedFields.Contains(field))
        {
            return $"The package tries to change the submitted value {fact.Field} to '{fact.Value}'. " +
                $"Submitted values belong to the person who entered them.";
        }

        if (!Enum.TryParse<CandidateFactType>(field,
            ignoreCase: true,
            out var factType) || !Enum.IsDefined(factType))
        {
            return $"'{fact.Field}' is not a value the coordinator may propose.";
        }

        if (!Enum.TryParse<DocumentType>(LettersOnly(fact.SourceDocument),
            ignoreCase: true,
            out var documentType)
            || !Enum.IsDefined(documentType)
            || documentType == DocumentType.Unknown)
        {
            return $"'{fact.SourceDocument}' is not a supporting document the coordinator may cite.";
        }

        if (!CapabilityWrites.TryPrepareProposal(onboardingCase,
            documentType,
            factType,
            fact.Value,
            out proposal,
            out var refusal))
        {
            return refusal;
        }

        var normalised = proposal.Fact;
        var stated = handoffs.Any(handoff =>
            handoff.Result.Analysed
            && handoff.Result.DocumentType == documentType
            && handoff.Result.Values.Any(value =>
                value.FactType == normalised.FactType
                && string.Equals(value.Value.Trim(),
                    normalised.Value,
                    StringComparison.OrdinalIgnoreCase)));

        return stated
            ? null
            : $"The package proposes {normalised.FactType} '{normalised.Value}' from the {documentType}" +
                $", but the document " +
              (
                  "specialist did not return that value for that "
                  + "document in this run."
              );
    }

    private static string LettersOnly(string? value) =>
        value is null ? string.Empty : new string(value.Where(char.IsLetter).ToArray());
}

/// <summary>The proposals and review reason that may be applied, and every
/// reason the package cannot be.</summary>
internal sealed record PackageValidation(IReadOnlyList<PreparedProposal> Proposals,
    string? ReviewReason,
    IReadOnlyList<string> Problems)
{
    public bool IsValid => Problems.Count == 0;
}
