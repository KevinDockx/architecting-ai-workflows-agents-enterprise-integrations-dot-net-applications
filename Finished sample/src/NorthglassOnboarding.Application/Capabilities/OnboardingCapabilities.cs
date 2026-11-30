using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// The application side of every model-callable capability. Each call loads the
/// case it
/// targets, asks <see cref="CapabilityPolicy"/> whether this caller may act on
/// it, does the
/// one narrow thing the capability exists for, and records the attempt on the
/// case,
/// whatever the outcome. A refusal is evidence too. The one exception is a call
/// during which
/// someone else saved the case: then nothing is saved, not even the attempt,
/// and the call fails
/// with the reason, so the caller can look again and call again. A read is the
/// exception to that
/// exception: it changed nothing, so its attempt is recorded again on the
/// stored case and its
/// result stands, which means a document analysis is never repeated because of
/// a conflict.
/// </summary>
public sealed class OnboardingCapabilities(IOnboardingCaseRepository cases,
    IEngagementRepository engagements,
    IContractorRegistry contractors,
    // Resolving the analyzer builds the chat client, so it is only resolved
    // when a document
    // is actually analysed. Every other capability works with no Foundry
    // settings at all.
    Lazy<IDocumentAnalyzer> analyzer,
    CaseRuleEvaluator rules,
    ICallerContext callerContext,
    TimeProvider timeProvider) : IOnboardingCapabilities
{
    public Task<CapabilityResult<EngagementRequirements>>
        GetEngagementRequirementsAsync(Guid caseId,
            CancellationToken cancellationToken = default) =>
        RunAsync(CapabilityNames.GetEngagementRequirements,
            caseId,
            async (onboardingCase,
                _) =>
        {
            var engagement = await engagements.FindAsync(onboardingCase.EngagementId,
                cancellationToken);
            if (engagement is null)
            {
                return Refuse<EngagementRequirements>($"Engagement {onboardingCase.EngagementId} was " +
                    $"not found.");
            }

            return Done(new EngagementRequirements(engagement.AllowedRole,
                engagement.MaximumRate,
                engagement.EngagementEndDate,
                engagement.EngagementOwner),
                (
                    "Returned the allowed role, maximum rate, end date "
                    + "and owner of the engagement."
                ));
        },
            cancellationToken);

    public Task<CapabilityResult<ExistingContractorCheck>>
        FindExistingContractorAsync(Guid caseId,
            CancellationToken cancellationToken = default) =>
        RunAsync(CapabilityNames.FindExistingContractor,
            caseId,
            async (onboardingCase,
                _) =>
        {
            var found = await contractors.FindAsync(new ContractorLookup(
                onboardingCase.SubcontractorFullName,
                onboardingCase.SubcontractorCompanyName,
                onboardingCase.SubcontractorEmail),
                cancellationToken);

            List<ContractorMatch> matches =
                [.. found.Select(contractor => new ContractorMatch(contractor.ContractorId,
                    contractor.FullName,
                    contractor.CompanyName,
                    contractor.Status))];

            return Done(new ExistingContractorCheck(matches.Count > 0,
                matches),
                matches.Count == 0
                    ? "No registered contractor matches this subcontractor."
                    : $"Already registered as " +
                        $"{string.Join(", ", matches.Select(match => match.ContractorId))}.");
        },
            cancellationToken);

    public Task<CapabilityResult<AnalyzedDocument>>
        AnalyzeSupportingDocumentAsync(Guid caseId,
            DocumentType documentType,
            CancellationToken cancellationToken = default) =>
        RunAsync(CapabilityNames.AnalyzeSupportingDocument,
            caseId,
            async (onboardingCase,
                _) =>
        {
            if (FindDocument(onboardingCase,
                documentType) is not { } document)
            {
                return Refuse<AnalyzedDocument>($"Case {onboardingCase.Reference} has no {documentType} " +
                    $"document.");
            }

            DocumentAnalysisOutcome produced;
            try
            {
                produced = await analyzer.Value.AnalyzeAsync(new DocumentAnalysisRequest(document.Id,
                    document.DocumentType,
                    document.FileName,
                    document.TextContent),
                    cancellationToken);
            }
            catch (DocumentAnalysisUnavailableException exception)
            {
                return Fail<AnalyzedDocument>(exception.Message);
            }

            var validation = AnalysisResultValidator.Validate(produced);
            if (!validation.IsUsable)
            {
                return Fail<AnalyzedDocument>(validation.RejectionReason);
            }

            return Done(new AnalyzedDocument(document.DocumentType,
                validation.Facts),
                $"Analysed the {document.DocumentType}: {validation.Facts.Count} value(s) proposed, " +
                    $"nothing recorded.");
        },
            cancellationToken);

    public Task<CapabilityResult<RecordedProposal>> RecordAnalysisProposalAsync(Guid caseId,
        DocumentType documentType,
        CandidateFactType field,
        string value,
        CancellationToken cancellationToken = default) =>
        RunAsync(CapabilityNames.RecordAnalysisProposal,
            caseId,
            async (onboardingCase,
                caller) =>
        {
            if (!CapabilityWrites.TryPrepareProposal(onboardingCase,
                documentType,
                field,
                value,
                out var proposal,
                out var refusal))
            {
                return Refuse<RecordedProposal>(refusal);
            }

            var at = timeProvider.GetUtcNow();
            CapabilityWrites.ApplyProposal(onboardingCase,
                proposal,
                proposedBy: caller.Name,
                at);

            // On a case in review the rules run again in this unit of work, so
            // the new value is
            // checked before anything is saved.
            var refresh = await rules.RefreshAsync(onboardingCase,
                at,
                cancellationToken);

            return Done(new RecordedProposal(proposal.Document.DocumentType,
                proposal.Fact.FactType,
                proposal.Fact.Value),
                refresh is null
                    ? CapabilityWrites.DescribeProposal(proposal)
                    : $"{CapabilityWrites.DescribeProposal(proposal)} {refresh.Describe()}");
        },
            cancellationToken);

    public Task<CapabilityResult<ReviewRequested>> RequestHumanReviewAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken = default) =>
        RunAsync(CapabilityNames.RequestHumanReview,
            caseId,
            (onboardingCase,
                caller) =>
        {
            if (!CapabilityWrites.TryPrepareReviewReason(reason,
                out var trimmed,
                out var refusal))
            {
                return Refuse<ReviewRequested>(refusal);
            }

            var at = timeProvider.GetUtcNow();
            onboardingCase.RequestReview(caller.Name,
                trimmed,
                at);

            return Done(new ReviewRequested(DecisionOutcome.Pending,
                at),
                $"Requested human review: {trimmed}");
        },
            cancellationToken);

    private Task<CapabilityResult<T>> RunAsync<T>(string capability,
        Guid caseId,
        Func<OnboardingCase, Caller, Step<T>> perform,
        CancellationToken cancellationToken)
        where T : class =>
        RunAsync(capability,
            caseId,
            (onboardingCase,
                caller) => Task.FromResult(perform(onboardingCase,
                    caller)),
            cancellationToken);

    private async Task<CapabilityResult<T>> RunAsync<T>(string capability,
        Guid caseId,
        Func<OnboardingCase, Caller, Task<Step<T>>> perform,
        CancellationToken cancellationToken)
        where T : class
    {
        var onboardingCase = await cases.FindAsync(caseId,
            cancellationToken);
        if (onboardingCase is null)
        {
            // There is no case to record the attempt on, so the refusal goes
            // back to the caller only.
            return CapabilityResult<T>.Rejected($"Onboarding case '{caseId}' was not found.");
        }

        var caller = callerContext.Current;

        var step = CapabilityPolicy.IsAllowed(capability,
            caller,
            onboardingCase,
            out var refusal)
            ? await perform(onboardingCase,
                caller)
            : Refuse<T>(refusal);

        onboardingCase.RecordCapabilityAttempt(capability,
            CapabilityPolicy.RuleFor(capability)?.Effect,
            caller,
            step.Result.Outcome,
            step.Detail,
            timeProvider.GetUtcNow());

        try
        {
            await cases.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrentCaseUpdateException exception) when (CapabilityPolicy
            .RuleFor(capability)?.Effect != CapabilityEffect.Read)
        {
            return CapabilityResult<T>.Failed(exception.Message);
        }
        catch (ConcurrentCaseUpdateException)
        {
            // A read changed nothing but the log, so its result stands and only
            // the attempt is
            // recorded again, on the stored case. Repeating the read could mean
            // asking the model again.
            return await RecordReadAgainAsync(capability,
                caseId,
                caller,
                step,
                cancellationToken);
        }

        return step.Result;
    }

    private async Task<CapabilityResult<T>> RecordReadAgainAsync<T>(string capability,
        Guid caseId,
        Caller? caller,
        Step<T> step,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await CaseConcurrency.RetryAsync(async () =>
            {
                var stored = await cases.FindAsync(caseId,
                    cancellationToken)
                    ?? throw new KeyNotFoundException($"Onboarding case '{caseId}' was not found.");

                stored.RecordCapabilityAttempt(capability,
                    CapabilityEffect.Read,
                    caller,
                    step.Result.Outcome,
                    step.Detail,
                    timeProvider.GetUtcNow());
                await cases.SaveChangesAsync(cancellationToken);

                return step.Result;
            });
        }
        catch (ConcurrentCaseUpdateException exception)
        {
            return CapabilityResult<T>.Failed(exception.Message);
        }
    }

    private static SupportingDocument? FindDocument(OnboardingCase onboardingCase,
        DocumentType documentType) =>
        onboardingCase.Documents.FirstOrDefault(document => document.DocumentType == documentType);

    private static Step<T> Done<T>(T value,
        string detail) where T : class =>
        new(CapabilityResult<T>.Completed(value),
            detail);

    private static Step<T> Refuse<T>(string reason) where T : class =>
        new(CapabilityResult<T>.Rejected(reason),
            reason);

    private static Step<T> Fail<T>(string reason) where T : class =>
        new(CapabilityResult<T>.Failed(reason),
            reason);

    /// <summary>A result for the caller, and the line that goes into the case's
    /// capability log.</summary>
    private readonly record struct Step<T>(CapabilityResult<T> Result,
        string Detail)
        where T : class;
}
