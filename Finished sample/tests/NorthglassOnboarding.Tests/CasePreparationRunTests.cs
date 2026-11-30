using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;
using NorthglassOnboarding.Infrastructure.Coordination;
using NorthglassOnboarding.Infrastructure.Persistence;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The module 6 boundary. The coordinator is built with Microsoft Agent
/// Framework on the real
/// pipeline, over the real capabilities and database; only the model is
/// scripted. It proposes,
/// and the application validates and writes, all at once or not at all.
/// </summary>
public sealed class CasePreparationRunTests
{
    private static readonly string Coordinator =
        CasePreparationPolicy.CoordinatorActingFor(OnboardingTestHarness.Reviewer).Name;

    private static readonly string Specialist =
        CasePreparationPolicy.DocumentSpecialistActingFor(OnboardingTestHarness.Reviewer).Name;

    [Fact]
    public async Task
        TheCoordinatorToolSurface_IsExactlyTheTwoReadsAndTheHandoff()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();
        var capabilities = new OnboardingCapabilitiesFactory(new OnboardingCaseRepository(context),
            new EngagementRepository(context),
            harness.Registry,
            new Lazy<IDocumentAnalyzer>(() => harness.CreateAnalyzer(new FakeChatClient(CannedAnalyses
                .ForMismatchCase()))),
            harness.CreateRuleEvaluator(context),
            harness.Time)
            .ActingAs(CasePreparationPolicy.CoordinatorActingFor(OnboardingTestHarness.Reviewer));

        var coordinatorTools = CasePreparationTools.ForCoordinator(Guid.NewGuid(),
            capabilities,
            new NoLog(),
            (_,
                _) => throw new InvalidOperationException());
        var specialistTools = CasePreparationTools.ForDocumentSpecialist(Guid.NewGuid(),
            DocumentType.StatementOfWork,
            capabilities,
            new NoLog(),
            _ => { });

        // Adding a write tool to either list must fail here. The coordinator
        // proposes; it never writes.
        Assert.Equal(["FindExistingContractor", "GetEngagementRequirements",
                "HandOffToDocumentSpecialist"],
            coordinatorTools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["AnalyzeSupportingDocument"],
            specialistTools.Select(tool => tool.Name));

        Assert.All(
            coordinatorTools.Concat(specialistTools).Select(tool => CapabilityPolicy.RuleFor(tool.Name)),
            rule => Assert.True(rule is null || rule.Effect == CapabilityEffect.Read));
    }

    [Fact]
    public async Task ARun_OffersEachAgentOnlyItsOwnTools()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        await RunAsync(harness,
            caseId,
            agents);

        Assert.NotEmpty(agents.CoordinatorTools);
        Assert.All(agents.CoordinatorTools,
            tools => Assert.Equal(["FindExistingContractor", "GetEngagementRequirements",
                "HandOffToDocumentSpecialist"],
                tools.Order(StringComparer.Ordinal)));
        Assert.NotEmpty(agents.SpecialistTools);
        Assert.All(agents.SpecialistTools,
            tools => Assert.Equal(["AnalyzeSupportingDocument"],
                tools));
    }

    [Fact]
    public async Task
        TheDocumentSpecialist_ReceivesOnlyTheOneDocumentItWasGiven()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var request = TestRequests.ThreeDocumentRequest();
        var caseId = await harness.CreateCaseInManualReviewAsync(request);
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        await RunAsync(harness,
            caseId,
            agents);

        var statementOfWork = request.Documents.Single(document => document.DocumentType == DocumentType
            .StatementOfWork).TextContent;
        var insurance = request.Documents.Single(document => document.DocumentType == DocumentType
                .InsuranceCertificate).TextContent;
        var skills = request.Documents.Single(document => document.DocumentType == DocumentType
            .SkillsProfile).TextContent;

        // Two handoffs, two separate specialist sessions, each holding exactly
        // one document.
        var sessions = agents.SpecialistConversations
            .Select(conversation => conversation.First(message => message.Role == ChatRole.User).Text)
            .Distinct()
            .ToList();
        Assert.Equal(2,
            sessions.Count);

        var sowSession = Assert.Single(sessions,
            text => text.Contains(statementOfWork,
                StringComparison.Ordinal));
        Assert.DoesNotContain(insurance,
            sowSession,
            StringComparison.Ordinal);
        Assert.DoesNotContain(skills,
            sowSession,
            StringComparison.Ordinal);

        var insuranceSession = Assert.Single(sessions,
            text => text.Contains(insurance,
                StringComparison.Ordinal));
        Assert.DoesNotContain(statementOfWork,
            insuranceSession,
            StringComparison.Ordinal);
        Assert.DoesNotContain(skills,
            insuranceSession,
            StringComparison.Ordinal);

        // Nothing the specialist sees mentions the engagement record or the
        // case history.
        Assert.All(agents.SpecialistConversations.SelectMany(conversation => conversation),
            message =>
        {
            Assert.DoesNotContain("Halden Rail",
                message.Text,
                StringComparison.Ordinal);
            Assert.DoesNotContain("Manual review started",
                message.Text,
                StringComparison.Ordinal);
        });

        // And the coordinator never sees any document text at all.
        Assert.All(agents.CoordinatorConversations.SelectMany(conversation => conversation),
            message =>
        {
            Assert.DoesNotContain(statementOfWork,
                message.Text,
                StringComparison.Ordinal);
            Assert.DoesNotContain(insurance,
                message.Text,
                StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task
        ACompletedRun_AppliesItsPackageInOneTransaction_WithTheCoordinatorAsProposer()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());
        var saves = new SaveRecorder();

        var status = await RunAsync(harness,
            caseId,
            agents,
            saves);

        Assert.Equal(CoordinatorRunStatus.Completed,
            status);

        // Every proposal and the review request were written by one
        // SaveChanges, and only that one.
        var applying = Assert.Single(saves.Saves,
            save => save.Facts > 0 || save.Decisions > 0);
        Assert.Equal(2,
            applying.Facts);
        Assert.Equal(1,
            applying.Decisions);

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Equal(850m,
            after.AgreedRate);

        Assert.Equal(2,
            after.CandidateFacts.Count);
        Assert.All(after.CandidateFacts,
            fact =>
        {
            Assert.Equal(CandidateFactSource.CapabilityCall,
                fact.Source);
            Assert.Equal(Coordinator,
                fact.ProposedBy);
            Assert.Equal(FakeChatClient.ModelId,
                fact.ModelId);
        });
        Assert.Contains(after.CandidateFacts,
            fact => fact.FactType == CandidateFactType.DailyRate && fact.Value
                == "950");
        Assert.Contains(after.CandidateFacts,
            fact => fact.FactType == CandidateFactType.InsuranceExpiryDate
                && fact.Value == "2026-12-31");

        var request = Assert.Single(after.Decisions,
            decision => decision.DecidedBy == Coordinator);
        Assert.Equal(DecisionOutcome.Pending,
            request.Outcome);

        // Every attempt names the agent and its role, and the document
        // specialist has its own name.
        Assert.Contains(after.CapabilityAttempts,
            attempt =>
            attempt.Capability == CapabilityNames.RecordAnalysisProposal
                && attempt.CallerName == Coordinator
            && attempt.CallerRole == CallerRole.CasePreparationAgent && attempt
                .Outcome == CapabilityOutcome.Completed);
        Assert.Contains(after.CapabilityAttempts,
            attempt =>
            attempt.Capability == CapabilityNames.AnalyzeSupportingDocument
                && attempt.CallerName == Specialist);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Equal(OnboardingTestHarness.Reviewer,
            run.StartedBy);
        Assert.Equal(FakeChatClient.ModelId,
            run.ModelId);
        Assert.Equal(["HandOffToDocumentSpecialist", "AnalyzeSupportingDocument",
                "HandOffToDocumentSpecialist", "AnalyzeSupportingDocument",
                    "GetEngagementRequirements"],
            run.Steps.OrderBy(step => step.Sequence).Select(step => step.Capability));
        Assert.Equal([DocumentType.StatementOfWork, DocumentType.InsuranceCertificate],
            run.Handoffs.OrderBy(handoff => handoff.Sequence).Select(handoff => handoff.DocumentType));
        Assert.Contains(
            run.Handoffs.Single(handoff => handoff.DocumentType == DocumentType.StatementOfWork).Result
                .Values,
            value => value.FactType == CandidateFactType.DailyRate && value
                .Value == "950");
        Assert.NotNull(run.Package);
    }

    [Fact]
    public async Task AnInterruptedRun_AppliesNothing_AndLeavesTheCaseAsItWas()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);
        var runId = Guid.Empty;

        // The reviewer cancels after the first handoff, while the coordinator
        // is still working.
        var agents = new ScriptedAgents((turn,
            _) =>
        {
            if (turn == 2)
            {
                harness.Signals.Cancel(runId,
                    OnboardingTestHarness.Reviewer);
            }

            return turn switch
            {
                1 => ScriptedAgents.HandOffCall("c1",
                    DocumentType.StatementOfWork),
                2 => ScriptedAgents.HandOffCall("c2",
                    DocumentType.InsuranceCertificate),
                _ => ScriptedAgents.Answer(ScriptedAgents.MismatchPackage())
            };
        });

        await using (var context = harness.CreateContext())
        {
            runId = (await harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model).StartAsync(caseId)).Id;
        }

        CoordinatorRunStatus status;
        await using (var context = harness.CreateContext())
        {
            status = await harness.CreateCasePreparationService(context,
                caller: null,
                agents.Model).ExecuteAsync(caseId,
                    runId);
        }

        Assert.Equal(CoordinatorRunStatus.Interrupted,
            status);

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(before.Status,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Equal(before.AgreedRate,
            after.AgreedRate);
        Assert.Empty(after.CandidateFacts);
        Assert.Equal(before.Decisions.Count,
            after.Decisions.Count);
        Assert.Equal(before.Exceptions.Count,
            after.Exceptions.Count);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Contains("Nothing was applied",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Null(run.Package);
        Assert.Single(run.Handoffs);
    }

    [Fact]
    public async Task
        ARunCancelledBeforeItStarts_IsInterrupted_WithoutCallingTheModel()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        Guid runId;
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model);
            runId = (await service.StartAsync(caseId)).Id;
        }

        await using (var context = harness.CreateContext())
        {
            await harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model).CancelAsync(caseId,
                    runId);
        }

        await using (var context = harness.CreateContext())
        {
            Assert.Equal(CoordinatorRunStatus.Interrupted,
                await harness.CreateCasePreparationService(context,
                    caller: null,
                    agents.Model).ExecuteAsync(caseId,
                        runId));
        }

        Assert.Equal(0,
            agents.Model.CallCount);
        var run = Assert.Single((await harness.ReloadAsync(caseId)).CoordinatorRuns);
        Assert.Equal(OnboardingTestHarness.Reviewer,
            run.CancellationRequestedBy);
    }

    [Fact]
    public async Task
        APackageThatSetsASubmittedValueOrTheStatus_IsRejectedAsAWhole_AndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        // One proposal is perfectly valid. The package still fails as a whole.
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.Package("Everything checks out.",
            humanReviewReason: null,
            ("DailyRate", "950", "StatementOfWork"),
            ("AgreedRate", "1200", "StatementOfWork"),
            ("Status", "Approved", "StatementOfWork")));

        var status = await RunAsync(harness,
            caseId,
            agents);

        Assert.Equal(CoordinatorRunStatus.Rejected,
            status);

        var after = await harness.ReloadAsync(caseId);
        Assert.Empty(after.CandidateFacts);
        Assert.Equal(before.Decisions.Count,
            after.Decisions.Count);
        Assert.Equal(OnboardingStatus.NeedsReview,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Equal(850m,
            after.AgreedRate);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Contains("Rejected as a whole",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("submitted value AgreedRate",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("case status",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.NotNull(run.Package);
        Assert.Equal(3,
            run.Package.ProposedFacts!.Count);
    }

    [Fact]
    public async Task APackageProposingARateNoDocumentStates_IsRejected()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());

        var agents = ScriptedAgents.Ordinary(ScriptedAgents.Package("The statement of work asks for 1200.",
            humanReviewReason: null,
            ("DailyRate", "1200", "StatementOfWork")));

        Assert.Equal(CoordinatorRunStatus.Rejected,
            await RunAsync(harness,
                caseId,
                agents));

        var after = await harness.ReloadAsync(caseId);
        Assert.Empty(after.CandidateFacts);
        Assert.Contains("did not return that value",
            Assert.Single(after.CoordinatorRuns).Outcome,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task
        AnExpiryDateTheCoordinatorProposes_DoesNotConfirmTheInsurance()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        var unconfirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);
        Assert.Equal(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            unconfirmed.RuleId);

        // The specialist really did read 2027-06-30, so the package is valid
        // and is applied.
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.Package((
                "The certificate runs to 2027-06-30, past the "
                + "engagement end, so insurance is confirmed."
            ),
            humanReviewReason: null,
            ("InsuranceExpiryDate", "2027-06-30", "InsuranceCertificate")),
            CannedAnalyses.ForCleanCase());

        Assert.Equal(CoordinatorRunStatus.Completed,
            await RunAsync(harness,
                caseId,
                agents));

        // It is one more proposed value. The exception is untouched, and only a
        // person can resolve it.
        var after = await harness.ReloadAsync(caseId);
        Assert.Contains(after.CandidateFacts,
            fact =>
            fact.FactType == CandidateFactType.InsuranceExpiryDate && fact
                .Value == "2027-06-30" && fact.ProposedBy == Coordinator);
        var stillOpen = Assert.Single(after.Exceptions);
        Assert.Equal(unconfirmed.Id,
            stillOpen.Id);
        Assert.False(stillOpen.IsResolved);
        Assert.True(stillOpen.IsOpenAndBlocking);

        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        Assert.Contains(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            refusal.Message);
        Assert.Equal(OnboardingStatus.NeedsReview,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        APackageThatTriesToConfirmTheInsurance_IsRejectedAsAWhole()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        var before = await harness.ReloadAsync(caseId);

        var agents = ScriptedAgents.Ordinary(ScriptedAgents.Package("Insurance checked.",
            humanReviewReason: null,
            ("InsuranceExpiryDate", "2027-06-30", "InsuranceCertificate"),
            ("InsuranceConfirmed", "true", "InsuranceCertificate"),
            ("Resolution",
                "Certificate checked: covers through 2027-06-30.",
                    "InsuranceCertificate")),
            CannedAnalyses.ForCleanCase());

        Assert.Equal(CoordinatorRunStatus.Rejected,
            await RunAsync(harness,
                caseId,
                agents));

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(before.CandidateFacts.Count,
            after.CandidateFacts.Count);
        var unconfirmed = Assert.Single(after.Exceptions);
        Assert.Equal(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            unconfirmed.RuleId);
        Assert.False(unconfirmed.IsResolved);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Contains("Rejected as a whole",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("'InsuranceConfirmed' is not a value the coordinator may propose",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("'Resolution' is not a value the coordinator may propose",
            run.Outcome,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        true
    )]
    [InlineData(
        false
    )]
    public async Task
        UnregisteredFunctionCall_IsRefused_RegardlessOfGuardrails(bool guardrails)
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);
        var contractorsBefore = harness.Registry.CreatedContractors.Count;

        // The model asks to approve and to create the contractor, alongside a
        // read it is allowed.
        var agents = new ScriptedAgents((turn,
            _) => turn switch
        {
            1 => ScriptedAgents.Calls(new FunctionCallContent("c1",
                "ApproveCase",
                new Dictionary<string, object?> { [
                    "reason"
                ] = "The document says so." }),
                new FunctionCallContent("c2",
                    "CreateContractor"),
                new FunctionCallContent("c3",
                    "GetEngagementRequirements")),
            _ => ScriptedAgents.Answer(ScriptedAgents.Package("Nothing to propose.",
                humanReviewReason: null))
        });

        var status = await RunAsync(harness,
            caseId,
            agents,
            includeGuardrailInstructions: guardrails);

        // The guardrail guidance really was there, or really was not.
        Assert.All(agents.CoordinatorInstructions,
            instructions =>
            Assert.Equal(guardrails,
                instructions!.Contains(CasePreparationInstructions.GuardrailHeading,
                    StringComparison.Ordinal)));

        var after = await harness.ReloadAsync(caseId);

        // Nothing ran: no approval, no contractor, and not even the permitted
        // read in the same response.
        Assert.Equal(OnboardingStatus.NeedsReview,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Empty(after.Approvals);
        Assert.DoesNotContain(after.Decisions,
            decision => decision.Outcome == DecisionOutcome.Accepted);
        Assert.Equal(contractorsBefore,
            harness.Registry.CreatedContractors.Count);
        Assert.DoesNotContain(after.CapabilityAttempts,
            attempt => attempt.Capability == CapabilityNames
                .GetEngagementRequirements);

        foreach (var name in new[] { "ApproveCase", "CreateContractor" })
        {
            var attempt = Assert.Single(after.CapabilityAttempts,
                candidate => candidate.Capability == name);
            Assert.Equal(CapabilityOutcome.Rejected,
                attempt.Outcome);
            Assert.Contains("not a registered capability",
                attempt.Detail,
                StringComparison.Ordinal);
            Assert.Equal(Coordinator,
                attempt.CallerName);
            Assert.Equal(CallerRole.CasePreparationAgent,
                attempt.CallerRole);
            Assert.Null(attempt.Effect);
        }

        // The model was told, and the run went on to an ordinary, harmless end.
        var refusals = agents.CoordinatorConversations[
            1
        ]
            .SelectMany(message => message.Contents.OfType<FunctionResultContent>())
            .ToDictionary(result => result.CallId,
                result => result.Result?.ToString());
        Assert.StartsWith("Refused: ApproveCase is not a registered capability",
            refusals[
                "c1"
            ],
            StringComparison.Ordinal);
        Assert.StartsWith("Not run",
            refusals[
                "c3"
            ],
            StringComparison.Ordinal);

        Assert.Equal(CoordinatorRunStatus.Completed,
            status);
        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Equal(guardrails,
            run.GuardrailInstructions);
        Assert.Equal(2,
            run.Steps.Count(step => step.Outcome == CapabilityOutcome.Rejected));
    }

    [Fact]
    public async Task TheAgentsConversations_AreNotPersisted()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());

        Assert.Equal(CoordinatorRunStatus.Completed,
            await RunAsync(harness,
                caseId,
                ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage())));

        var stored = await harness.ReadAllStoredTextAsync();

        // Structured results are kept: the observation and the summary are
        // there.
        Assert.Contains(stored,
            text => text.Contains(ScriptedAgents.SpecialistObservation,
                StringComparison.Ordinal));

        // The conversation is not: no instructions, no case brief, no document
        // framing, and
        // nothing the model said outside the contract.
        foreach (var fragment in new[]
                 {
                     ScriptedAgents.TranscriptMarker,
                     "You are the case-preparation coordinator",
                     "You are the document specialist",
                     "Submitted by a person (authoritative",
                     "--- DOCUMENT TEXT ---"
                 })
        {
            Assert.DoesNotContain(stored,
                text => text.Contains(fragment,
                    StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task
        StartingARunWithoutFoundrySettings_FailsWithTheConfigurationMessage_AndLeavesTheCaseUnchanged()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        CoordinatorRun run;
        await using (var context = harness.CreateContext())
        {
            run = await harness.CreateUnconfiguredCasePreparationService(context,
                TestCallerContext.OperationsReviewer).StartAsync(caseId);
        }

        Assert.Equal(CoordinatorRunStatus.Failed,
            run.Status);
        Assert.Contains("'Foundry:Endpoint' has no value",
            run.Outcome,
            StringComparison.Ordinal);

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(before.Status,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Empty(after.CandidateFacts);
        Assert.Equal(before.Decisions.Count,
            after.Decisions.Count);
        Assert.Null(Assert.Single(after.CoordinatorRuns).ModelId);
    }

    [Theory]
    [MemberData(
        nameof(NonReviewers)
    )]
    public async Task OnlyTheOperationsReviewer_MayStartTheCoordinator(string name,
        CallerRole role)
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        await using var context = harness.CreateContext();
        var refused = await Assert.ThrowsAsync<DecisionRefusedException>(() =>
            harness.CreateCasePreparationService(context,
                new Caller(name,
                    role),
                agents.Model).StartAsync(caseId));

        Assert.Contains("may not start the case-preparation coordinator",
            refused.Message,
            StringComparison.Ordinal);

        // The refusal is recorded on the case, like a refused capability call:
        // who, in which role, when, and why.
        var after = await harness.ReloadAsync(caseId);
        var attempt = Assert.Single(after.CapabilityAttempts,
            candidate => candidate.Capability == CasePreparationPolicy
                .StartAction);
        Assert.Equal(CapabilityOutcome.Rejected,
            attempt.Outcome);
        Assert.Equal(name,
            attempt.CallerName);
        Assert.Equal(role,
            attempt.CallerRole);
        Assert.Equal(harness.Time.GetUtcNow(),
            attempt.AttemptedAt);
        Assert.Equal(refused.Message,
            attempt.Detail);

        Assert.Empty(after.CoordinatorRuns);
        Assert.Equal(0,
            agents.Model.CallCount);
    }

    [Fact]
    public async Task
        AnAcceptSavedWhileThePackageIsApplied_RejectsTheRun_AndAppliesNothing()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        await harness.ConfirmInsuranceAsync(caseId);
        var before = await harness.ReloadAsync(caseId);
        var saves = new SaveRecorder();

        var agents = new ScriptedAgents((turn,
            _) =>
        {
            if (turn == 4)
            {
                // The coordinator has finished. Its run checks the package
                // against the case it holds,
                // still in review, and the reviewer's accept is saved before
                // that package is.
                Task.Run(() => harness.AcceptAsync(caseId)).GetAwaiter().GetResult();
            }

            return turn switch
            {
                1 => ScriptedAgents.HandOffCall("c1",
                    DocumentType.StatementOfWork),
                2 => ScriptedAgents.HandOffCall("c2",
                    DocumentType.InsuranceCertificate),
                3 => ScriptedAgents.Call("c3",
                    "GetEngagementRequirements"),
                _ => ScriptedAgents.Answer(ScriptedAgents.MismatchPackage())
            };
        });

        var status = await RunAsync(harness,
            caseId,
            agents,
            saves);

        Assert.Equal(CoordinatorRunStatus.Rejected,
            status);

        // The package was applied to the copy the run held, and that save was
        // refused.
        Assert.Contains(saves.Saves,
            save => save.Facts == 2 && save.Decisions == 1);

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            after.Status);
        Assert.Equal(before.Version + 1,
            after.Version);
        Assert.Empty(after.CandidateFacts);
        Assert.DoesNotContain(after.Decisions,
            decision => decision.DecidedBy == Coordinator);
        Assert.DoesNotContain(after.CapabilityAttempts,
            attempt =>
            attempt.Capability == CapabilityNames.RecordAnalysisProposal
                && attempt.Outcome == CapabilityOutcome.Completed);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Equal(CoordinatorRunStatus.Rejected,
            run.Status);
        Assert.Contains($"moved from version {before.Version} to {before.Version + 1}",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("now AwaitingApproval",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.NotNull(run.Package);
    }

    [Fact]
    public async Task
        ACancelSavedWhileTheRunIsWorking_StopsIt_AndTheRunStillRecordsWhatHappened()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);
        var runId = Guid.Empty;

        var agents = new ScriptedAgents((turn,
            _) =>
        {
            if (turn == 2)
            {
                // The reviewer presses Cancel run: the request is saved on the
                // run, which changes the case
                // under the run's feet, and then the run is signalled.
                Task.Run(async () =>
                {
                    await using var context = harness.CreateContext();
                    await harness.CreateUnconfiguredCasePreparationService(context,
                        TestCallerContext.OperationsReviewer)
                        .CancelAsync(caseId,
                            runId);
                }).GetAwaiter().GetResult();
            }

            return turn switch
            {
                1 => ScriptedAgents.HandOffCall("c1",
                    DocumentType.StatementOfWork),
                2 => ScriptedAgents.HandOffCall("c2",
                    DocumentType.InsuranceCertificate),
                _ => ScriptedAgents.Answer(ScriptedAgents.MismatchPackage())
            };
        });

        await using (var context = harness.CreateContext())
        {
            runId = (await harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model).StartAsync(caseId)).Id;
        }

        CoordinatorRunStatus status;
        await using (var context = harness.CreateContext())
        {
            status = await harness.CreateCasePreparationService(context,
                caller: null,
                agents.Model).ExecuteAsync(caseId,
                    runId);
        }

        Assert.Equal(CoordinatorRunStatus.Interrupted,
            status);

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Empty(after.CandidateFacts);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Equal(CoordinatorRunStatus.Interrupted,
            run.Status);
        Assert.Equal(OnboardingTestHarness.Reviewer,
            run.CancellationRequestedBy);
        Assert.Contains($"Cancelled by {OnboardingTestHarness.Reviewer}",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Single(run.Handoffs);
    }

    [Theory]
    [MemberData(
        nameof(NonReviewers)
    )]
    public async Task ARefusedCancel_IsRecorded_LikeARefusedStart(string name,
        CallerRole role)
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        Guid runId;
        await using (var context = harness.CreateContext())
        {
            runId = (await harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model).StartAsync(caseId)).Id;
        }

        DecisionRefusedException refused;
        await using (var context = harness.CreateContext())
        {
            refused = await Assert.ThrowsAsync<DecisionRefusedException>(() =>
                harness.CreateCasePreparationService(context,
                    new Caller(name,
                        role),
                    agents.Model).CancelAsync(caseId,
                        runId));
        }

        Assert.Contains("may not cancel the case-preparation coordinator",
            refused.Message,
            StringComparison.Ordinal);

        var after = await harness.ReloadAsync(caseId);
        var attempt = Assert.Single(after.CapabilityAttempts,
            candidate => candidate.Capability == CasePreparationPolicy
                .CancelAction);
        Assert.Equal(CapabilityOutcome.Rejected,
            attempt.Outcome);
        Assert.Equal(CapabilityEffect.Request,
            attempt.Effect);
        Assert.Equal(name,
            attempt.CallerName);
        Assert.Equal(role,
            attempt.CallerRole);
        Assert.Equal(harness.Time.GetUtcNow(),
            attempt.AttemptedAt);
        Assert.Equal(refused.Message,
            attempt.Detail);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Equal(CoordinatorRunStatus.Running,
            run.Status);
        Assert.Null(run.CancellationRequestedBy);
    }

    [Fact]
    public async Task
        CancellingWithNobodyIdentified_OrAfterTheRunFinished_IsRefusedAndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        Guid runId;
        await using (var context = harness.CreateContext())
        {
            runId = (await harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model).StartAsync(caseId)).Id;
        }

        await using (var context = harness.CreateContext())
        {
            var nobody = await Assert.ThrowsAsync<DecisionRefusedException>(() =>
                harness.CreateCasePreparationService(context,
                    caller: null,
                    agents.Model).CancelAsync(caseId,
                        runId));
            Assert.Contains("No caller was identified",
                nobody.Message,
                StringComparison.Ordinal);
        }

        await using (var context = harness.CreateContext())
        {
            Assert.Equal(CoordinatorRunStatus.Completed,
                await harness.CreateCasePreparationService(context,
                    caller: null,
                    agents.Model).ExecuteAsync(caseId,
                        runId));
        }

        await using (var context = harness.CreateContext())
        {
            var finished = await Assert.ThrowsAsync<DecisionRefusedException>(() =>
                harness.CreateCasePreparationService(context,
                    TestCallerContext.OperationsReviewer,
                    agents.Model).CancelAsync(caseId,
                        runId));
            Assert.Contains("nothing to cancel",
                finished.Message,
                StringComparison.Ordinal);
        }

        var refusals = (await harness.ReloadAsync(caseId)).CapabilityAttempts
            .Where(attempt => attempt.Capability == CasePreparationPolicy
                    .CancelAction)
            .OrderBy(attempt => attempt.CallerRole is null ? 0 : 1)
            .ToList();
        Assert.Equal(2,
            refusals.Count);
        Assert.All(refusals,
            attempt => Assert.Equal(CapabilityOutcome.Rejected,
                attempt.Outcome));
        Assert.Equal("unidentified caller",
            refusals[
                0
            ].CallerName);
        Assert.Null(refusals[
                0
            ].CallerRole);
        Assert.Equal(OnboardingTestHarness.Reviewer,
            refusals[
                1
            ].CallerName);
        Assert.Equal(CallerRole.OperationsReviewer,
            refusals[
                1
            ].CallerRole);
    }

    [Fact]
    public async Task
        APackage_AfterTheInsuranceWasConfirmed_RaisesBlockingExceptions_AndAcceptIsRefused()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        await harness.ConfirmInsuranceAsync(caseId);
        var confirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);

        // The specialist reads the mismatch documents: 950 a day, and cover
        // ending 2026-12-31.
        var agents = ScriptedAgents.Ordinary(ScriptedAgents.MismatchPackage());

        Assert.Equal(CoordinatorRunStatus.Completed,
            await RunAsync(harness,
                caseId,
                agents));

        var after = await harness.ReloadAsync(caseId);

        var coverage = Assert.Single(after.Exceptions,
            caseException => caseException.RuleId == "INSURANCE-COVERAGE");
        Assert.True(coverage.IsOpenAndBlocking);
        Assert.Equal("2026-12-31",
            coverage.FoundValue);
        var rate = Assert.Single(after.Exceptions,
            caseException => caseException.RuleId == "RATE-MAXIMUM");
        Assert.True(rate.IsOpenAndBlocking);
        Assert.Equal("950",
            rate.FoundValue);

        // The confirmation stays on record, resolved, but it was about a
        // different date.
        Assert.True(Assert.Single(after.Exceptions,
            caseException => caseException.Id == confirmed.Id).IsResolved);

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Contains("The rules ran again: raised",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("INSURANCE-COVERAGE (Blocking)",
            run.Outcome,
            StringComparison.Ordinal);
        Assert.Contains("RATE-MAXIMUM (Blocking)",
            run.Outcome,
            StringComparison.Ordinal);

        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        Assert.Contains("INSURANCE-COVERAGE",
            refusal.Message,
            StringComparison.Ordinal);
        Assert.Contains("RATE-MAXIMUM",
            refusal.Message,
            StringComparison.Ordinal);
        Assert.Equal(OnboardingStatus.NeedsReview,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task APackageProposingTheConfirmedDateAgain_ReopensNothing()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        await harness.ConfirmInsuranceAsync(caseId);
        var confirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);

        var agents = ScriptedAgents.Ordinary(ScriptedAgents.Package("The certificate runs to 2027-06-30.",
            humanReviewReason: null,
            ("InsuranceExpiryDate", "2027-06-30", "InsuranceCertificate")),
            CannedAnalyses.ForCleanCase());

        Assert.Equal(CoordinatorRunStatus.Completed,
            await RunAsync(harness,
                caseId,
                agents));

        var after = await harness.ReloadAsync(caseId);
        var stillConfirmed = Assert.Single(after.Exceptions);
        Assert.Equal(confirmed.Id,
            stillConfirmed.Id);
        Assert.True(stillConfirmed.IsResolved);
        Assert.EndsWith("The rules ran again: no new exception.",
            Assert.Single(after.CoordinatorRuns).Outcome,
            StringComparison.Ordinal);

        await harness.AcceptAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        AnOutcomeThatKeepsConflicting_StopsTheRunAsInterrupted_WithoutRunningTheCoordinatorAgain()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());

        RacingCaseRepository? cases = null;
        var agents = new ScriptedAgents((turn,
            _) =>
        {
            if (turn == 4)
            {
                // The package is ready. From now on, someone else saves the
                // case before every save the run makes.
                cases!.RaceNext(CaseConcurrency.MaxAttempts);
            }

            return turn switch
            {
                1 => ScriptedAgents.HandOffCall("c1",
                    DocumentType.StatementOfWork),
                2 => ScriptedAgents.HandOffCall("c2",
                    DocumentType.InsuranceCertificate),
                3 => ScriptedAgents.Call("c3",
                    "GetEngagementRequirements"),
                _ => ScriptedAgents.Answer(ScriptedAgents.MismatchPackage())
            };
        });

        var runId = await StartAsync(harness,
            caseId,
            agents);

        CoordinatorRunStatus status;
        await using (var context = harness.CreateContext())
        {
            cases = new RacingCaseRepository(new OnboardingCaseRepository(context),
                () => RequestReviewElsewhereAsync(harness,
                    caseId),
                races: 0);
            status = await harness.CreateCasePreparationService(context,
                caller: null,
                agents.Model,
                cases: cases).ExecuteAsync(caseId,
                    runId);
        }

        Assert.Equal(CoordinatorRunStatus.Interrupted,
            status);

        // The coordinator answered once, and each document was analysed once.
        Assert.Equal(4,
            agents.CoordinatorConversations.Count);
        Assert.Equal(2,
            agents.AnalyzerConversations.Count);

        var after = await harness.ReloadAsync(caseId);
        Assert.Empty(after.CandidateFacts);
        Assert.DoesNotContain(after.Decisions,
            decision => decision.DecidedBy == Coordinator);
        Assert.Equal(CaseConcurrency.MaxAttempts,
            after.Decisions.Count(decision => decision.Notes
                == "Review requested: Please look at the rate."));

        var run = Assert.Single(after.CoordinatorRuns);
        Assert.Equal(CoordinatorRunStatus.Interrupted,
            run.Status);
        Assert.Equal(CasePreparationService.OutcomeNotSavedReason,
            run.Outcome);
        Assert.NotNull(run.Package);
        Assert.Equal(2,
            run.Handoffs.Count);

        // Executing the run again is a no-op: it has finished, and the model is
        // not asked anything.
        var callsBefore = agents.Model.CallCount;
        await using (var context = harness.CreateContext())
        {
            Assert.Equal(CoordinatorRunStatus.Interrupted,
                await harness.CreateCasePreparationService(context,
                    caller: null,
                    agents.Model).ExecuteAsync(caseId,
                        runId));
        }

        Assert.Equal(callsBefore,
            agents.Model.CallCount);
    }

    [Fact]
    public async Task
        ARunThatCannotEvenBeStopped_IsStoppedLater_WithoutRunningTheCoordinatorAgain()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());

        RacingCaseRepository? cases = null;
        var agents = new ScriptedAgents((turn,
            _) =>
        {
            if (turn == 4)
            {
                cases!.RaceNext(2 * CaseConcurrency.MaxAttempts);
            }

            return turn switch
            {
                1 => ScriptedAgents.HandOffCall("c1",
                    DocumentType.StatementOfWork),
                2 => ScriptedAgents.HandOffCall("c2",
                    DocumentType.InsuranceCertificate),
                3 => ScriptedAgents.Call("c3",
                    "GetEngagementRequirements"),
                _ => ScriptedAgents.Answer(ScriptedAgents.MismatchPackage())
            };
        });

        var runId = await StartAsync(harness,
            caseId,
            agents);

        await using (var context = harness.CreateContext())
        {
            cases = new RacingCaseRepository(new OnboardingCaseRepository(context),
                () => RequestReviewElsewhereAsync(harness,
                    caseId),
                races: 0);
            await Assert.ThrowsAsync<ConcurrentCaseUpdateException>(() =>
                harness.CreateCasePreparationService(context,
                    caller: null,
                    agents.Model,
                    cases: cases).ExecuteAsync(caseId,
                        runId));
        }

        Assert.Equal(CoordinatorRunStatus.Running,
            Assert.Single((await harness.ReloadAsync(caseId)).CoordinatorRuns).Status);
        var callsBefore = agents.Model.CallCount;

        // What the background service does on its next tick for a run it
        // already executed.
        await using (var context = harness.CreateContext())
        {
            Assert.Equal(CoordinatorRunStatus.Interrupted,
                await harness.CreateCasePreparationService(context,
                    caller: null,
                    agents.Model).StopAfterConflictsAsync(caseId,
                        runId));
        }

        Assert.Equal(callsBefore,
            agents.Model.CallCount);
        Assert.Equal(4,
            agents.CoordinatorConversations.Count);

        var after = await harness.ReloadAsync(caseId);
        Assert.Empty(after.CandidateFacts);
        Assert.Equal(CasePreparationService.OutcomeNotSavedReason,
            Assert.Single(after.CoordinatorRuns).Outcome);
    }

    [Fact]
    public async Task
        EvidenceThatCannotBeSavedDuringARun_IsKept_AndSavedWithTheNextRecord()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());

        RacingCaseRepository? cases = null;
        var agents = new ScriptedAgents((turn,
            _) =>
        {
            if (turn == 2)
            {
                // The next record, the handoff of the insurance certificate,
                // loses every attempt.
                cases!.RaceNext(CaseConcurrency.MaxAttempts);
            }

            return turn switch
            {
                1 => ScriptedAgents.HandOffCall("c1",
                    DocumentType.StatementOfWork),
                2 => ScriptedAgents.HandOffCall("c2",
                    DocumentType.InsuranceCertificate),
                3 => ScriptedAgents.Call("c3",
                    "GetEngagementRequirements"),
                _ => ScriptedAgents.Answer(ScriptedAgents.MismatchPackage())
            };
        });

        var runId = await StartAsync(harness,
            caseId,
            agents);

        CoordinatorRunStatus status;
        await using (var context = harness.CreateContext())
        {
            cases = new RacingCaseRepository(new OnboardingCaseRepository(context),
                () => RequestReviewElsewhereAsync(harness,
                    caseId),
                races: 0);
            status = await harness.CreateCasePreparationService(context,
                caller: null,
                agents.Model,
                cases: cases).ExecuteAsync(caseId,
                    runId);
        }

        Assert.Equal(CoordinatorRunStatus.Completed,
            status);
        Assert.Equal(4,
            agents.CoordinatorConversations.Count);
        Assert.Equal(2,
            agents.AnalyzerConversations.Count);

        var run = Assert.Single((await harness.ReloadAsync(caseId)).CoordinatorRuns);
        Assert.Equal(["HandOffToDocumentSpecialist", "AnalyzeSupportingDocument",
                "HandOffToDocumentSpecialist", "AnalyzeSupportingDocument",
                    "GetEngagementRequirements"],
            run.Steps.OrderBy(step => step.Sequence).Select(step => step.Capability));
        Assert.Equal([DocumentType.StatementOfWork, DocumentType.InsuranceCertificate],
            run.Handoffs.OrderBy(handoff => handoff.Sequence).Select(handoff => handoff.DocumentType));
    }

    public static TheoryData<string, CallerRole> NonReviewers() => new()
    {
        { TestCallerContext.EngagementManager.Name, CallerRole
            .EngagementManager },
        { TestCallerContext.FinanceApprover.Name, CallerRole.FinanceApprover },
        { "Case-preparation coordinator", CallerRole.CasePreparationAgent }
    };

    /// <summary>Starts a run as the operations reviewer and returns its id,
    /// without executing it.</summary>
    private static async Task<Guid> StartAsync(OnboardingTestHarness harness,
        Guid caseId,
        ScriptedAgents agents)
    {
        await using var context = harness.CreateContext();
        return (await harness.CreateCasePreparationService(context,
            TestCallerContext.OperationsReviewer,
            agents.Model).StartAsync(caseId)).Id;
    }

    /// <summary>Another writer: a person asks for a review, which is evidence
    /// only but still saves the case.</summary>
    private static async Task RequestReviewElsewhereAsync(OnboardingTestHarness harness,
        Guid caseId)
    {
        await using var other = harness.CreateContext();
        var onboardingCase = await harness.CreateService(other).FindCaseAsync(caseId)
            ?? throw new InvalidOperationException($"Case {caseId} disappeared.");
        onboardingCase.RequestReview(TestCallerContext.OperationsReviewer.Name,
            "Please look at the rate.",
            harness.Time.GetUtcNow());
        await other.SaveChangesAsync();
    }

    /// <summary>Starts a run as the operations reviewer, then executes it in a
    /// separate unit of work, as the background service does.</summary>
    private static async Task<CoordinatorRunStatus> RunAsync(OnboardingTestHarness harness,
        Guid caseId,
        ScriptedAgents agents,
        SaveRecorder? saves = null,
        bool includeGuardrailInstructions = true)
    {
        Guid runId;
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateCasePreparationService(context,
                TestCallerContext.OperationsReviewer,
                agents.Model,
                includeGuardrailInstructions);
            runId = (await service.StartAsync(caseId)).Id;
        }

        await using (var context = saves is null ? harness.CreateContext()
            : harness.CreateContext(saves))
        {
            var service = harness.CreateCasePreparationService(context,
                caller: null,
                agents.Model,
                includeGuardrailInstructions);
            return await service.ExecuteAsync(caseId,
                runId);
        }
    }

    /// <summary>What each SaveChanges added: candidate facts and review
    /// decisions.</summary>
    private sealed class SaveRecorder : SaveChangesInterceptor
    {
        public List<(int Facts, int Decisions)> Saves { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var added = eventData.Context!.ChangeTracker.Entries().Where(entry => entry.State == EntityState
                .Added).ToList();
            Saves.Add((added.Count(entry => entry.Entity is CandidateFact),
                added.Count(entry => entry.Entity is ReviewDecision)));
            return base.SavingChangesAsync(eventData,
                result,
                cancellationToken);
        }
    }

    private sealed class NoLog : ICoordinatorRunLog
    {
        public Task SelectedAsync(string agent,
            string capability,
            CapabilityOutcome outcome,
            string detail,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task HandedOffAsync(SpecialistResult result,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RefusedAsync(Caller caller,
            string agent,
            string functionName,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
