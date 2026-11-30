using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Infrastructure.Contractors;

namespace NorthglassOnboarding.Tests;

public class ContractorHandoffTests
{
    [Fact]
    public async Task
        ApprovingTheLastRequiredApproval_MovesTheCaseToProvisioning_AndWritesTheOutboxMessage()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var (engagement, finance) = await ApprovalsOfAsync(harness,
            caseId);

        await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        // One approval is not enough: no state change and nothing published
        // yet.
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            (await harness.ReloadAsync(caseId)).Status);
        Assert.Empty(await harness.OutboxMessagesForAsync(caseId));

        await harness.CallbackAsync(caseId,
            finance.ExternalReference,
            ApprovalOutcome.Approved,
            finance.ApproverName);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Provisioning,
            reloaded.Status);
        Assert.Null(reloaded.ContractorReference);

        var message = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(ContractorHandoff.MessageType,
            message.Type);
        Assert.Equal(caseId,
            message.CorrelationId);
        Assert.Equal(OutboxMessageState.Pending,
            message.State);
        Assert.Equal(0,
            message.Attempts);

        var payload = message.ReadPayload<CreateContractorMessage>();
        Assert.Equal(caseId,
            payload.CaseId);
        Assert.Equal($"{caseId}:v{reloaded.Version}",
            payload.IdempotencyKey);
        Assert.Equal(new NewContractor("Ida Fernqvist",
            "Fernqvist Software AB",
            "ida@fernqvist.example"),
            payload.Contractor);
    }

    [Fact]
    public async Task
        WhenTheOutboxMessageCannotBeWritten_TheStateChangeIsRolledBackWithIt()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var (engagement, finance) = await ApprovalsOfAsync(harness,
            caseId);
        await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        await using (var context = harness.CreateContext(new FailOutboxInsertInterceptor()))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                harness.CreateCallbackService(context).HandleAsync(new ApprovalCallback(
                    finance.ExternalReference,
                    caseId,
                    ApprovalOutcome.Approved,
                    finance.ApproverName,
                    null)));
        }

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);
        Assert.Equal(ApprovalStatus.Pending,
            reloaded.Approvals.Single(a => a.DecisionType == DecisionType.FinanceApproval).Status);
        Assert.DoesNotContain(reloaded.Decisions,
            decision => decision.DecisionType == DecisionType.FinanceApproval);
        Assert.Empty(await harness.OutboxMessagesForAsync(caseId));
    }

    [Fact]
    public async Task
        AFailureBeforeSaveChanges_LeavesNeitherTheStateChangeNorTheMessage()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var (engagement, finance) = await ApprovalsOfAsync(harness,
            caseId);
        await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        await using (var context = harness.CreateContext())
        {
            var onboardingCase = await harness.CreateService(context).FindCaseAsync(caseId);
            onboardingCase!.ReceiveApprovalCallback(finance.ExternalReference,
                ApprovalOutcome.Approved,
                finance.ApproverName,
                null,
                harness.Time.GetUtcNow());
            Assert.Equal(OnboardingStatus.Provisioning,
                onboardingCase.Status);
            context.OutboxMessages.Add(ContractorHandoff.MessageFor(onboardingCase,
                harness.Time.GetUtcNow()));

            // The process dies here, before SaveChanges.
        }

        Assert.Equal(OnboardingStatus.AwaitingApproval,
            (await harness.ReloadAsync(caseId)).Status);
        Assert.Empty(await harness.OutboxMessagesForAsync(caseId));
    }
    [Fact]
    public async Task TheDispatcher_ProcessesAMessageOnce()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var messageId = (await harness.OutboxMessagesForAsync(caseId)).Single().Id;

        await DispatchAsync(harness,
            registry,
            messageId);
        await DispatchAsync(harness,
            registry,
            messageId);

        var message = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(OutboxMessageState.Processed,
            message.State);
        Assert.Equal(1,
            message.Attempts);
        Assert.Null(message.LastError);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Completed,
            reloaded.Status);
        Assert.Equal("CTR-1001",
            reloaded.ContractorReference);
        Assert.Equal(HandoffOutcome.Created,
            Assert.Single(reloaded.HandoffAttempts).Outcome);

        Assert.Single(registry.CreatedContractors);
        Assert.Empty(await ListDueAsync(harness,
            registry));
    }

    [Fact]
    public async Task
        ARedeliveredMessage_ForACompletedCase_DoesNotCreateASecondContractor()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var message = (await harness.OutboxMessagesForAsync(caseId)).Single();

        await DispatchAsync(harness,
            registry,
            message.Id);

        // A broker delivering the same message again goes straight to the
        // handler.
        await using (var context = harness.CreateContext())
        {
            var result = await harness.CreateContractorHandler(context,
                registry).HandleAsync(message);
            await context.SaveChangesAsync();
            Assert.True(result.Succeeded);
        }

        Assert.Single(registry.CreatedContractors);
        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal("CTR-1001",
            reloaded.ContractorReference);
        Assert.Single(reloaded.HandoffAttempts);
    }

    [Fact]
    public async Task
        ARedeliveredMessage_WhoseFirstCommitWasLost_ReconcilesInsteadOfCreatingAgain()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var message = (await harness.OutboxMessagesForAsync(caseId)).Single();

        // The registry creates the contractor, then the process dies before
        // anything is saved.
        await using (var context = harness.CreateContext())
        {
            await harness.CreateContractorHandler(context,
                registry).HandleAsync(message);
        }

        Assert.Equal(OnboardingStatus.Provisioning,
            (await harness.ReloadAsync(caseId)).Status);

        await DispatchAsync(harness,
            registry,
            message.Id);

        var created = Assert.Single(registry.CreatedContractors);
        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Completed,
            reloaded.Status);
        Assert.Equal(created.ContractorId,
            reloaded.ContractorReference);
        Assert.Equal(HandoffOutcome.Reconciled,
            Assert.Single(reloaded.HandoffAttempts).Outcome);
    }

    [Fact]
    public async Task
        AnAmbiguousTimeout_IsReconciled_AndLeavesExactlyOneContractorAndACompletedCase()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        registry.Configure(ContractorRegistryMode.AmbiguousTimeout,
            TimeSpan.Zero);
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var message = (await harness.OutboxMessagesForAsync(caseId)).Single();
        var key = message.ReadPayload<CreateContractorMessage>().IdempotencyKey;

        await DispatchAsync(harness,
            registry,
            message.Id);

        var created = Assert.Single(registry.CreatedContractors);
        Assert.Equal(key,
            created.IdempotencyKey);
        Assert.Equal(caseId,
            created.CorrelationId);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Completed,
            reloaded.Status);
        Assert.Equal(created.ContractorId,
            reloaded.ContractorReference);

        var attempt = Assert.Single(reloaded.HandoffAttempts);
        Assert.Equal(HandoffOutcome.Reconciled,
            attempt.Outcome);
        Assert.Contains("timed out",
            attempt.Detail);

        var processed = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(OutboxMessageState.Processed,
            processed.State);
        Assert.Equal(1,
            processed.Attempts);
    }

    [Fact]
    public async Task
        AnUnavailableRegistry_IsRetriedABoundedNumberOfTimes_ThenTheCaseNeedsAttention()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        registry.Configure(ContractorRegistryMode.Unavailable,
            TimeSpan.Zero);
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var messageId = (await harness.OutboxMessagesForAsync(caseId)).Single().Id;
        var policy = OutboxRetryPolicy.Default;

        for (var attempt = 1; attempt <= policy.MaxAttempts; attempt++)
        {
            Assert.Equal([messageId],
                await ListDueAsync(harness,
                    registry));

            var message = await DispatchAsync(harness,
                registry,
                messageId);
            Assert.Equal(attempt,
                message!.Attempts);

            if (attempt < policy.MaxAttempts)
            {
                // Backoff: not due again until the delay for this attempt has
                // passed.
                Assert.Equal(harness.Time.GetUtcNow() + policy.DelayAfter(attempt),
                    message.NextAttemptAt);
                Assert.Empty(await ListDueAsync(harness,
                    registry));
                harness.Time.Advance(policy.DelayAfter(attempt));
            }
        }

        harness.Time.Advance(TimeSpan.FromHours(1));
        Assert.Empty(await ListDueAsync(harness,
            registry));

        var failed = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(OutboxMessageState.Failed,
            failed.State);
        Assert.Equal(policy.MaxAttempts,
            failed.Attempts);
        Assert.Equal("The contractor registry is unavailable.",
            failed.LastError);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            reloaded.Status);
        Assert.Null(reloaded.ContractorReference);

        var evidence = Assert.Single(reloaded.Exceptions,
            e => e.RuleId == OnboardingCase.ContractorHandoffFailedRuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            evidence.Severity);
        Assert.Contains($"after {policy.MaxAttempts} attempt(s)",
            evidence.Description);
        Assert.Contains($"{caseId}:v",
            evidence.Description);

        Assert.Equal([.. Enumerable.Repeat(HandoffOutcome.Failed,
            policy.MaxAttempts), HandoffOutcome.GaveUp],
            reloaded.HandoffAttempts.OrderBy(a => a.AttemptedAt).ThenBy(a => a.Outcome).Select(a => a
                .Outcome));
        Assert.Empty(registry.CreatedContractors);
    }

    [Fact]
    public async Task
        TheOutboxPath_SurvivesAnUnavailableRegistry_OnceItComesBack()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        registry.Configure(ContractorRegistryMode.Unavailable,
            TimeSpan.Zero);
        // Approving does not touch the registry, so it succeeds regardless.
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var messageId = (await harness.OutboxMessagesForAsync(caseId)).Single().Id;

        await DispatchAsync(harness,
            registry,
            messageId);
        Assert.Equal(OnboardingStatus.Provisioning,
            (await harness.ReloadAsync(caseId)).Status);

        registry.Configure(ContractorRegistryMode.Normal,
            TimeSpan.Zero);
        harness.Time.Advance(OutboxRetryPolicy.Default.DelayAfter(1));
        await DispatchAsync(harness,
            registry,
            messageId);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Completed,
            reloaded.Status);
        Assert.Equal([HandoffOutcome.Failed, HandoffOutcome.Created],
            reloaded.HandoffAttempts.OrderBy(a => a.Attempt).Select(a => a.Outcome));
        Assert.Single(registry.CreatedContractors);
    }

    private static async Task<(CaseApproval Engagement, CaseApproval Finance)>
        ApprovalsOfAsync(OnboardingTestHarness harness,
            Guid caseId)
    {
        var approvals = (await harness.ReloadAsync(caseId)).CurrentApprovals;
        return (approvals.Single(a => a.DecisionType == DecisionType.EngagementApproval),
                approvals.Single(a => a.DecisionType == DecisionType.FinanceApproval));
    }
    private static async Task<OutboxMessage?> DispatchAsync(OnboardingTestHarness harness,
        IContractorRegistry registry,
        Guid messageId)
    {
        await using var context = harness.CreateContext();
        return await harness.CreateDispatcher(context,
            registry).DispatchAsync(messageId);
    }

    private static async Task<IReadOnlyList<Guid>> ListDueAsync(OnboardingTestHarness harness,
        IContractorRegistry registry)
    {
        await using var context = harness.CreateContext();
        return await harness.CreateDispatcher(context,
            registry).ListDueAsync();
    }

    /// <summary>Fails the command that writes the outbox message, as a crash or
    /// a full disk would.</summary>
    private sealed class FailOutboxInsertInterceptor : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
        {
            ThrowIfOutboxInsert(command);
            return base.ReaderExecutingAsync(command,
                eventData,
                result,
                cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>>
            NonQueryExecutingAsync(DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
        {
            ThrowIfOutboxInsert(command);
            return base.NonQueryExecutingAsync(command,
                eventData,
                result,
                cancellationToken);
        }

        private static void ThrowIfOutboxInsert(DbCommand command)
        {
            if (command.CommandText.Contains("INSERT INTO \"OutboxMessages\"",
                StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated failure while writing the outbox message.");
            }
        }
    }
}
