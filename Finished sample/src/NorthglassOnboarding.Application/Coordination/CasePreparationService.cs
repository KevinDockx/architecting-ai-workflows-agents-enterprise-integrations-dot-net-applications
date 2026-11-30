using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// Starts, cancels and executes runs of the case-preparation coordinator. The
/// coordinator
/// proposes and this service writes: it decides what the coordinator may see,
/// validates the
/// package that comes back, and applies it through the ordinary proposal and
/// review-request
/// paths in one transaction, running the rules again on the case with the new
/// values. A run that
/// is interrupted, fails or hands back an invalid package applies nothing.
///
/// A run takes a while, and people keep working on the case meanwhile. Every
/// write the run makes
/// finds the case again first and is saved under the case's concurrency token,
/// so when someone
/// else saved the case in between, the write is made again on the stored case
/// instead of on the
/// copy the run started with. What the run produced is kept, never produced
/// again: evidence that
/// could not be saved yet goes with the next save, and when the outcome itself
/// keeps conflicting
/// the run stops as Interrupted after a bounded number of attempts. The
/// coordinator never runs
/// twice because a save conflicted.
/// </summary>
public sealed class CasePreparationService(IOnboardingCaseRepository cases,
    // Resolving the coordinator builds the chat client, so it only happens when
    // a run starts.
    // A missing Foundry setting surfaces then, with the same message analysis
    // gives.
    Lazy<ICasePreparationCoordinator> coordinator,
    CoordinatorRunSignals signals,
    CaseRuleEvaluator rules,
    ICallerContext callerContext,
    TimeProvider timeProvider)
{
    /// <summary>Why a run stopped when its outcome could not be
    /// saved.</summary>
    public static readonly string OutcomeNotSavedReason =
        $"Stopped: the case was changed by someone else {CaseConcurrency.MaxAttempts} times while this " +
            $"run's outcome was being saved. " +
        (
            "Nothing was applied, and the coordinator was not run again. "
            + "Start a new run if the case still needs one."
        );

    /// <summary>
    /// Records a new run for the background service to execute, and returns at
    /// once. When the
    /// model is not configured the run is recorded as failed straight away,
    /// with the reason.
    /// </summary>
    public async Task<CoordinatorRun> StartAsync(Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var onboardingCase = await FindAsync(caseId,
            cancellationToken);
        var caller = callerContext.Current;

        if (!CasePreparationPolicy.CanStart(caller,
            onboardingCase,
            out var refusal))
        {
            // A refused start is evidence, like a refused capability call or
            // recovery action:
            // who tried, in which role, when, and why the application said no.
            onboardingCase.RecordCapabilityAttempt(CasePreparationPolicy.StartAction,
                CapabilityEffect.Request,
                caller,
                CapabilityOutcome.Rejected,
                refusal,
                timeProvider.GetUtcNow());
            await cases.SaveChangesAsync(cancellationToken);

            throw new DecisionRefusedException(refusal);
        }

        ICasePreparationCoordinator? ready = null;
        string? unavailable = null;
        try
        {
            ready = coordinator.Value;
        }
        catch (DocumentAnalysisUnavailableException exception)
        {
            unavailable = exception.Message;
        }

        var now = timeProvider.GetUtcNow();
        var run = onboardingCase.BeginCoordinatorRun(caller.Name,
            CasePreparationPolicy.CoordinatorActingFor(caller.Name).Name,
            ready?.IncludesGuardrailInstructions,
            ready?.ModelId,
            now);

        if (unavailable is not null)
        {
            run.Fail(unavailable,
                now);
        }

        await cases.SaveChangesAsync(cancellationToken);
        return run;
    }

    /// <summary>
    /// Asks a running coordinator to stop. Nothing it prepared is applied. A
    /// refused cancel is
    /// recorded like a refused start: who tried, in which role, when, and why.
    /// The run saves its
    /// steps as it goes, so a cancel that collides with one of those saves is
    /// simply made again
    /// on the stored case; it only asks the run to stop, and never decides
    /// anything about the case.
    /// </summary>
    public async Task CancelAsync(Guid caseId,
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var caller = callerContext.Current;

        var refusal = await CaseConcurrency.RetryAsync(async () =>
        {
            var onboardingCase = await FindAsync(caseId,
                cancellationToken);
            var run = onboardingCase.CoordinatorRuns.FirstOrDefault(candidate => candidate.Id == runId)
                ?? throw new ArgumentException(
                    $"Coordinator run '{runId}' does not belong to case '{onboardingCase.Reference}'.",
                    nameof(runId));
            var now = timeProvider.GetUtcNow();

            if (CasePreparationPolicy.CanCancel(caller,
                out var refused) && run.Status == CoordinatorRunStatus.Running)
            {
                run.RequestCancellation(caller.Name,
                    now);
            }
            else
            {
                refused ??= $"The coordinator run is {run.Status}, so there is nothing to cancel.";
                onboardingCase.RecordCapabilityAttempt(CasePreparationPolicy.CancelAction,
                    CapabilityEffect.Request,
                    caller,
                    CapabilityOutcome.Rejected,
                    refused,
                    now);
            }

            await cases.SaveChangesAsync(cancellationToken);
            return refused;
        });

        if (refusal is not null)
        {
            throw new DecisionRefusedException(refusal);
        }

        signals.Cancel(runId,
            caller!.Name);
    }

    public Task<IReadOnlyList<PendingCoordinatorRun>> ListRunningAsync(CancellationToken cancellationToken =
        default) =>
        cases.ListRunningCoordinatorRunsAsync(cancellationToken);

    /// <summary>Marks a run the application stopped in the middle of. Its
    /// conversation is gone, and nothing was applied.</summary>
    public Task AbandonAsync(Guid caseId,
        Guid runId,
        CancellationToken cancellationToken = default) =>
        RecordAsync(caseId,
            runId,
            (_,
                run) =>
        {
            if (run.Status == CoordinatorRunStatus.Running)
            {
                run.Interrupt((
                        "The application stopped during the run. Nothing "
                        + "was applied, and the case is as it was."
                    ),
                    timeProvider.GetUtcNow());
            }
        },
            cancellationToken);

    /// <summary>
    /// Executes one run to the end. Called by the background service, never by
    /// a request.
    /// </summary>
    public async Task<CoordinatorRunStatus> ExecuteAsync(Guid caseId,
        Guid runId,
        CancellationToken stoppingToken = default)
    {
        using var lease = signals.Begin(runId,
            stoppingToken);

        var onboardingCase = await FindAsync(caseId,
            stoppingToken);
        var run = onboardingCase.CoordinatorRuns.Single(candidate => candidate.Id == runId);

        if (run.Status != CoordinatorRunStatus.Running)
        {
            return run.Status;
        }

        if (run.CancellationRequestedBy is { } cancelledBefore)
        {
            var interrupted = await RecordAsync(caseId,
                runId,
                (_,
                    current) =>
                current.Interrupt($"Cancelled by {cancelledBefore} before it started. Nothing was applied.",
                    timeProvider.GetUtcNow()),
                CancellationToken.None);
            return interrupted.Status;
        }

        var coordinatorCaller = CasePreparationPolicy.CoordinatorActingFor(run.StartedBy);
        var request = new CoordinatorRequest(onboardingCase.Id,
            BriefFor(onboardingCase),
            [.. onboardingCase.Documents.Select(document => new DocumentBrief(document.DocumentType,
                document.FileName,
                document.TextContent))],
            coordinatorCaller,
            CasePreparationPolicy.DocumentSpecialistActingFor(run.StartedBy));
        var log = new RunLog(this,
            caseId,
            runId,
            timeProvider);

        Func<OnboardingCase, CoordinatorRun, Task> finish;
        ReviewPackage? produced = null;
        try
        {
            var result = await coordinator.Value.PrepareAsync(request,
                log,
                lease.Token);
            produced = result.Package;

            // The package is only applied once it is complete. A cancel that
            // arrives now still wins.
            lease.Token.ThrowIfCancellationRequested();

            finish = result.Package is { } package
                ? (current,
                    currentRun) => ApplyAsync(current,
                        currentRun,
                        package,
                        coordinatorCaller)
                : Synchronously((_,
                    currentRun) => currentRun.Reject(null,
                        $"Nothing was applied: {result.Problem}",
                        timeProvider.GetUtcNow()));
        }
        catch (OperationCanceledException) when (lease.Token
            .IsCancellationRequested)
        {
            var outcome = lease.CancelledBy is { } cancelledBy
                ? $"Cancelled by {cancelledBy}. Nothing was applied, and the case is as it was."
                : (
                    "The application stopped during the run. Nothing was "
                    + "applied, and the case is as it was."
                );
            finish = Synchronously((_,
                currentRun) => currentRun.Interrupt(outcome,
                    timeProvider.GetUtcNow()));
        }
        catch (DocumentAnalysisUnavailableException exception)
        {
            finish = Synchronously((_,
                currentRun) => currentRun.Fail(exception.Message,
                    timeProvider.GetUtcNow()));
        }

        // The outcome, and for a valid package everything it applies, are saved
        // in one unit, whatever
        // happened, including after a cancel, together with any evidence that
        // could not be saved yet.
        // If someone saved the case after it was checked, the outcome is
        // decided again on the stored
        // case, where a case that has left review rejects it. Only that
        // application is retried: when
        // the case keeps changing, the run stops instead, keeping the package
        // as evidence.
        try
        {
            var finished = await RecordAsync(caseId,
                runId,
                async (current,
                    currentRun) =>
            {
                log.RecordUnsaved(current,
                    currentRun);
                await finish(current,
                    currentRun);
            },
                CancellationToken.None);
            return finished.Status;
        }
        catch (ConcurrentCaseUpdateException)
        {
            var stopped = await StopAsync(caseId,
                runId,
                produced,
                log.RecordUnsaved,
                CancellationToken.None);
            return stopped.Status;
        }
    }

    /// <summary>
    /// Ends a run that this application already executed but whose outcome
    /// could not be saved, as
    /// Interrupted with <see cref="OutcomeNotSavedReason"/>. The background
    /// service calls this instead
    /// of executing the run again, so the coordinator never runs twice. A run
    /// that has already
    /// finished is left as it is.
    /// </summary>
    public async Task<CoordinatorRunStatus> StopAfterConflictsAsync(Guid caseId,
        Guid runId,
        CancellationToken cancellationToken = default) =>
        (await StopAsync(caseId,
            runId,
            package: null,
            unsaved: null,
            cancellationToken)).Status;

    private Task<CoordinatorRun> StopAsync(Guid caseId,
        Guid runId,
        ReviewPackage? package,
        Action<OnboardingCase, CoordinatorRun>? unsaved,
        CancellationToken cancellationToken) =>
        RecordAsync(caseId,
            runId,
            (current,
                currentRun) =>
        {
            if (currentRun.Status != CoordinatorRunStatus.Running)
            {
                return;
            }

            unsaved?.Invoke(current,
                currentRun);
            currentRun.Interrupt(OutcomeNotSavedReason,
                timeProvider.GetUtcNow(),
                package);
        },
            cancellationToken);

    /// <summary>
    /// Validates the package against the case as it is about to be saved and
    /// the handoffs of this
    /// run, then applies all of it or none of it. Applying goes through the
    /// same proposal and
    /// review-request paths, and the same <see cref="CapabilityPolicy"/>, as a
    /// person calling the
    /// capabilities, under the coordinator's own identity, and the rules then
    /// run again through the
    /// same <see cref="CaseRuleEvaluator"/>, so a proposed value cannot slip
    /// past a rule that already
    /// ran or past a reviewer's resolution. Nothing is saved here: the caller's
    /// single SaveChanges is
    /// the transaction, and the case's concurrency token makes it fail if the
    /// case changed after this
    /// copy was read.
    /// </summary>
    private async Task ApplyAsync(OnboardingCase onboardingCase,
        CoordinatorRun run,
        ReviewPackage package,
        Caller coordinatorCaller)
    {
        var now = timeProvider.GetUtcNow();
        var validation = ReviewPackageValidator.Validate(package,
            onboardingCase,
            run.Handoffs);
        var problems = new List<string>(validation.Problems);

        if (onboardingCase.Version != run.StartedForVersion || onboardingCase
            .Status != CasePreparationPolicy.StartingStatus)
        {
            problems.Insert(0,
                $"The case moved from version {run.StartedForVersion} to {onboardingCase.Version} " +
                    $"during the run " +
                $"and is now {onboardingCase.Status}.");
        }

        if (validation.Proposals.Count > 0
            && !CapabilityPolicy.IsAllowed(CapabilityNames.RecordAnalysisProposal,
                coordinatorCaller,
                onboardingCase,
                out var proposalRefusal))
        {
            problems.Add(proposalRefusal);
        }

        if (validation.ReviewReason is not null
            && !CapabilityPolicy.IsAllowed(CapabilityNames.RequestHumanReview,
                coordinatorCaller,
                onboardingCase,
                out var reviewRefusal))
        {
            problems.Add(reviewRefusal);
        }

        if (problems.Count > 0)
        {
            run.Reject(package,
                $"Rejected as a whole, nothing applied: {string.Join(" ", problems)}",
                now);
            return;
        }

        foreach (var proposal in validation.Proposals)
        {
            CapabilityWrites.ApplyProposal(onboardingCase,
                proposal,
                coordinatorCaller.Name,
                now,
                run.ModelId);
            onboardingCase.RecordCapabilityAttempt(CapabilityNames.RecordAnalysisProposal,
                CapabilityEffect.Propose,
                coordinatorCaller,
                CapabilityOutcome.Completed,
                $"{CapabilityWrites.DescribeProposal(proposal)} From the coordinator's review package.",
                now);
        }

        // The case is in review, so the rules have run before. They run again
        // on the new values here,
        // in this unit of work, and what they raise is part of what the run
        // applied.
        var refresh = validation.Proposals.Count > 0
            ? await rules.RefreshAsync(onboardingCase,
                now,
                CancellationToken.None)
            : null;

        if (validation.ReviewReason is { } reason)
        {
            onboardingCase.RequestReview(coordinatorCaller.Name,
                reason,
                now);
            onboardingCase.RecordCapabilityAttempt(CapabilityNames.RequestHumanReview,
                CapabilityEffect.Request,
                coordinatorCaller,
                CapabilityOutcome.Completed,
                $"Requested human review: {reason}",
                now);
        }

        run.Complete(package,
            $"Applied in one transaction: {validation.Proposals.Count} candidate fact(s)" +
            (validation.ReviewReason is null ? "."
                : " and a request for human review.") +
            (refresh is null ? string.Empty : $" {refresh.Describe()}"),
            now);
    }

    /// <summary>
    /// Records something on a run and saves it. The case is found again first:
    /// the copy this unit
    /// of work already holds while nobody else has saved it, and the stored
    /// case after a conflict
    /// discarded that copy. Either way the record is made on the case that is
    /// about to be saved.
    /// </summary>
    private Task<CoordinatorRun> RecordAsync(Guid caseId,
        Guid runId,
        Action<OnboardingCase, CoordinatorRun> record,
        CancellationToken cancellationToken) =>
        RecordAsync(caseId,
            runId,
            Synchronously(record),
            cancellationToken);

    private Task<CoordinatorRun> RecordAsync(Guid caseId,
        Guid runId,
        Func<OnboardingCase, CoordinatorRun, Task> record,
        CancellationToken cancellationToken) =>
        CaseConcurrency.RetryAsync(async () =>
        {
            var onboardingCase = await FindAsync(caseId,
                cancellationToken);
            var run = onboardingCase.CoordinatorRuns.Single(candidate => candidate.Id == runId);

            await record(onboardingCase,
                run);
            await cases.SaveChangesAsync(cancellationToken);

            return run;
        });

    private static Func<OnboardingCase, CoordinatorRun, Task> Synchronously(Action<OnboardingCase,
        CoordinatorRun> record) =>
        (onboardingCase,
            run) =>
        {
            record(onboardingCase,
                run);
            return Task.CompletedTask;
        };

    private static CaseBrief BriefFor(OnboardingCase onboardingCase)
    {
        var documentTypes = onboardingCase.Documents.ToDictionary(document => document.Id,
            document => document.DocumentType);

        return new CaseBrief(onboardingCase.Reference,
            onboardingCase.Status,
            onboardingCase.ProposedRole,
            onboardingCase.AgreedRate,
            onboardingCase.StartDate,
            onboardingCase.EndDate,
            [.. onboardingCase.Documents
                .OrderBy(document => document.DocumentType)
                .Select(document => new AttachedDocument(document.DocumentType,
                    document.FileName))],
            [.. onboardingCase.CandidateFacts
                .Where(fact => documentTypes.ContainsKey(fact.SupportingDocumentId))
                .Select(fact => new ExistingProposal(documentTypes[
                        fact.SupportingDocumentId
                    ],
                    fact.FactType,
                    fact.Value))]);
    }

    private async Task<OnboardingCase> FindAsync(Guid caseId,
        CancellationToken cancellationToken) =>
        await cases.FindAsync(caseId,
            cancellationToken)
            ?? throw new KeyNotFoundException($"Onboarding case '{caseId}' was not found.");

    /// <summary>
    /// Writes a run's evidence onto the case as it happens. Evidence only. A
    /// record that cannot be
    /// saved because the case keeps changing is kept, and saved with the next
    /// one or with the run's
    /// outcome, so a conflict never stops the run, never reaches the agents,
    /// and never makes anything
    /// they produced, such as a specialist's handoff, be produced again.
    /// </summary>
    private sealed class RunLog(CasePreparationService service,
        Guid caseId,
        Guid runId,
        TimeProvider timeProvider) : ICoordinatorRunLog
    {
        private readonly List<Action<OnboardingCase, CoordinatorRun>> _unsaved =
            [];

        public Task SelectedAsync(string agent,
            string capability,
            CapabilityOutcome outcome,
            string detail,
            CancellationToken cancellationToken)
        {
            var at = timeProvider.GetUtcNow();
            return KeepAsync((_,
                run) => run.AddStep(agent,
                    capability,
                    outcome,
                    detail,
                    at),
                cancellationToken);
        }

        public Task HandedOffAsync(SpecialistResult result,
            CancellationToken cancellationToken)
        {
            var at = timeProvider.GetUtcNow();
            return KeepAsync((_,
                run) => run.AddHandoff(result,
                    at),
                cancellationToken);
        }

        public Task RefusedAsync(Caller caller,
            string agent,
            string functionName,
            CancellationToken cancellationToken)
        {
            functionName = functionName.Length <= 64 ? functionName
                : functionName[
                    ..64
                ];
            var detail =
                $"{functionName} is not a registered capability for the {agent.ToLowerInvariant()}, so " +
                    $"it was not run.";
            var at = timeProvider.GetUtcNow();

            return KeepAsync((onboardingCase,
                run) =>
            {
                run.AddStep(agent,
                    functionName,
                    CapabilityOutcome.Rejected,
                    detail,
                    at);
                onboardingCase.RecordCapabilityAttempt(functionName,
                    CapabilityPolicy.RuleFor(functionName)?.Effect,
                    caller,
                    CapabilityOutcome.Rejected,
                    detail,
                    at);
            },
                cancellationToken);
        }

        /// <summary>Makes every record that has not been saved yet, in order,
        /// on the case about to be saved.</summary>
        public void RecordUnsaved(OnboardingCase onboardingCase,
            CoordinatorRun run)
        {
            foreach (var record in _unsaved)
            {
                record(onboardingCase,
                    run);
            }
        }

        private async Task KeepAsync(Action<OnboardingCase, CoordinatorRun> record,
            CancellationToken cancellationToken)
        {
            _unsaved.Add(record);

            try
            {
                await service.RecordAsync(caseId,
                    runId,
                    RecordUnsaved,
                    cancellationToken);
                _unsaved.Clear();
            }
            catch (ConcurrentCaseUpdateException)
            {
                // Kept for the next save. The run carries on with what it has.
            }
        }
    }
}