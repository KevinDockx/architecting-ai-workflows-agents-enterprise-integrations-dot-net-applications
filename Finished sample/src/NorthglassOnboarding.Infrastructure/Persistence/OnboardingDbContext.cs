using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;

namespace NorthglassOnboarding.Infrastructure.Persistence;

public sealed class OnboardingDbContext(DbContextOptions<OnboardingDbContext> options) : DbContext(options)
{
    private const string TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffffffZ";

    /// <summary>The case's optimistic concurrency token, a shadow property
    /// because only persistence needs it.</summary>
    private const string ConcurrencyStamp = nameof(ConcurrencyStamp);

    private const int SqliteUniqueConstraint = 2067;

    // SQLite cannot sort a DateTimeOffset column, so timestamps are stored as a
    // round-trippable UTC string, which sorts correctly and stays readable in
    // the file.
    private static readonly ValueConverter<DateTimeOffset,
        string> UtcTimestamp = new(value => value.ToUniversalTime().ToString(TimestampFormat,
            CultureInfo.InvariantCulture),
            value => DateTimeOffset.ParseExact(value,
                TimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles
                    .AssumeUniversal));

    public DbSet<OnboardingCase> OnboardingCases => Set<OnboardingCase>();

    public DbSet<Engagement> Engagements => Set<Engagement>();

    /// <summary>
    /// Published work, waiting to be delivered. It lives in the onboarding
    /// database on purpose,
    /// so it is written in the same transaction as the case change that
    /// produced it.
    /// </summary>
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Engagement>(engagement =>
        {
            engagement.ToTable("Engagements");
            engagement.HasKey(e => e.EngagementId);
            engagement.Property(e => e.EngagementId).HasMaxLength(32);
            engagement.Property(e => e.ClientName).HasMaxLength(200).IsRequired();
            engagement.Property(e => e.AllowedRole).HasMaxLength(200).IsRequired();
            engagement.Property(e => e.MaximumRate).HasColumnType("TEXT");
            engagement.Property(e => e.EngagementOwner).HasMaxLength(200).IsRequired();
        });

        modelBuilder.Entity<OnboardingCase>(onboardingCase =>
        {
            onboardingCase.ToTable("OnboardingCases");
            onboardingCase.HasKey(c => c.Id);
            onboardingCase.Property(c => c.Id).ValueGeneratedNever();
            onboardingCase.Property(c => c.Reference).HasMaxLength(32).IsRequired();
            onboardingCase.HasIndex(c => c.Reference).IsUnique();
            onboardingCase.Property(c => c.SubcontractorFullName).HasMaxLength(200).IsRequired();
            onboardingCase.Property(c => c.SubcontractorCompanyName).HasMaxLength(200).IsRequired();
            onboardingCase.Property(c => c.SubcontractorEmail).HasMaxLength(320).IsRequired();
            onboardingCase.Property(c => c.EngagementId).HasMaxLength(32).IsRequired();
            onboardingCase.Property(c => c.ProposedRole).HasMaxLength(200).IsRequired();
            onboardingCase.Property(c => c.AgreedRate).HasColumnType("TEXT");
            onboardingCase.Property(c => c.CreatedBy).HasMaxLength(200).IsRequired();
            onboardingCase.Property(c => c.Status).HasConversion<string>().HasMaxLength(32);
            onboardingCase.Property(c => c.CreatedAt).HasConversion(UtcTimestamp);
            onboardingCase.Property(c => c.UpdatedAt).HasConversion(UtcTimestamp);
            onboardingCase.Property(c => c.ContractorReference).HasMaxLength(64);
            onboardingCase.Property(c => c.AttentionReason).HasConversion<string>().HasMaxLength(32);

            // Renewed on every save that touches the case, including a save
            // that only adds evidence,
            // and checked on every update of the case row. See
            // StampTouchedCases.
            onboardingCase.Property<Guid>(ConcurrencyStamp).IsConcurrencyToken();

            // Documents and decisions belong to the case, so they are loaded
            // and saved with it.
            onboardingCase.HasMany(c => c.Documents)
                .WithOne()
                .HasForeignKey(d => d.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.Documents).UsePropertyAccessMode(PropertyAccessMode.Field);

            onboardingCase.HasMany(c => c.Decisions)
                .WithOne()
                .HasForeignKey(d => d.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.Decisions).UsePropertyAccessMode(PropertyAccessMode.Field);

            // What the model proposed, what the rules found, and the record of
            // every
            // analysis result the case saw all belong to the case as well.
            onboardingCase.HasMany(c => c.CandidateFacts)
                .WithOne()
                .HasForeignKey(f => f.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.CandidateFacts).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            onboardingCase.HasMany(c => c.Exceptions)
                .WithOne()
                .HasForeignKey(e => e.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.Exceptions).UsePropertyAccessMode(PropertyAccessMode.Field);

            onboardingCase.HasMany(c => c.AnalysisRuns)
                .WithOne()
                .HasForeignKey(r => r.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.AnalysisRuns).UsePropertyAccessMode(PropertyAccessMode.Field);

            // Every capability call made against the case, allowed or refused.
            onboardingCase.HasMany(c => c.CapabilityAttempts)
                .WithOne()
                .HasForeignKey(a => a.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.CapabilityAttempts).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            // Every attempt to hand the case to the contractor registry.
            onboardingCase.HasMany(c => c.HandoffAttempts)
                .WithOne()
                .HasForeignKey(a => a.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.HandoffAttempts).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            // The approvals the case requested, every callback it received, the
            // reminders and
            // escalations, and the recovery actions: the evidence behind each
            // human decision.
            onboardingCase.HasMany(c => c.Approvals)
                .WithOne()
                .HasForeignKey(a => a.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.Approvals).UsePropertyAccessMode(PropertyAccessMode.Field);

            onboardingCase.HasMany(c => c.ApprovalCallbacks)
                .WithOne()
                .HasForeignKey(a => a.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.ApprovalCallbacks).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            onboardingCase.HasMany(c => c.ApprovalFollowUps)
                .WithOne()
                .HasForeignKey(f => f.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.ApprovalFollowUps).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            onboardingCase.HasMany(c => c.RecoveryActions)
                .WithOne()
                .HasForeignKey(r => r.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.RecoveryActions).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            // Every coordinator run, with its selections, its handoffs and its
            // package. The
            // agents' conversations are not part of this: they were working
            // memory for the run.
            onboardingCase.HasMany(c => c.CoordinatorRuns)
                .WithOne()
                .HasForeignKey(r => r.OnboardingCaseId)
                .OnDelete(DeleteBehavior.Cascade);
            onboardingCase.Navigation(c => c.CoordinatorRuns).UsePropertyAccessMode(PropertyAccessMode
                .Field);

            onboardingCase.Ignore(c => c.CurrentApprovals);
            onboardingCase.Ignore(c => c.ActiveCoordinatorRun);
        });

        modelBuilder.Entity<SupportingDocument>(document =>
        {
            document.ToTable("SupportingDocuments");
            document.HasKey(d => d.Id);
            // The aggregate assigns identifiers, so SQLite never generates one.
            document.Property(d => d.Id).ValueGeneratedNever();
            document.Property(d => d.FileName).HasMaxLength(260).IsRequired();
            document.Property(d => d.TextContent).IsRequired();
            document.Property(d => d.DocumentType).HasConversion<string>().HasMaxLength(32);
            document.Property(d => d.UploadedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<ReviewDecision>(decision =>
        {
            decision.ToTable("ReviewDecisions");
            decision.HasKey(d => d.Id);
            decision.Property(d => d.Id).ValueGeneratedNever();
            decision.Property(d => d.DecidedBy).HasMaxLength(200).IsRequired();
            decision.Property(d => d.Notes).HasMaxLength(2000);
            decision.Property(d => d.DecisionType).HasConversion<string>().HasMaxLength(32);
            decision.Property(d => d.Outcome).HasConversion<string>().HasMaxLength(32);
            decision.Property(d => d.DecidedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<CandidateFact>(fact =>
        {
            fact.ToTable("CandidateFacts");
            fact.HasKey(f => f.Id);
            fact.Property(f => f.Id).ValueGeneratedNever();
            fact.Property(f => f.FactType).HasConversion<string>().HasMaxLength(32);
            fact.Property(f => f.Value).HasMaxLength(500).IsRequired();
            fact.Property(f => f.Source).HasConversion<string>().HasMaxLength(32);
            fact.Property(f => f.ProposedBy).HasMaxLength(200).IsRequired();
            fact.Property(f => f.ModelId).HasMaxLength(200);
            fact.Property(f => f.ProposedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<CaseException>(caseException =>
        {
            caseException.ToTable("CaseExceptions");
            caseException.HasKey(e => e.Id);
            caseException.Property(e => e.Id).ValueGeneratedNever();
            caseException.Property(e => e.RuleId).HasMaxLength(64).IsRequired();
            caseException.Property(e => e.Severity).HasConversion<string>().HasMaxLength(32);
            caseException.Property(e => e.Description).HasMaxLength(1000).IsRequired();
            caseException.Property(e => e.DetectedAt).HasConversion(UtcTimestamp);
            caseException.Property(e => e.OwnerRole).HasConversion<string>().HasMaxLength(32);
            caseException.Property(e => e.SubmittedValue).HasMaxLength(300);
            caseException.Property(e => e.FoundValue).HasMaxLength(300);
            caseException.Property(e => e.FoundIn).HasMaxLength(300);
            caseException.Property(e => e.ResolvedBy).HasMaxLength(200);
            caseException.Property(e => e.ResolvedAt).HasConversion(UtcTimestamp);
            caseException.Property(e => e.Resolution).HasMaxLength(1000);
        });

        modelBuilder.Entity<CaseApproval>(approval =>
        {
            approval.ToTable("CaseApprovals");
            approval.HasKey(a => a.Id);
            approval.Property(a => a.Id).ValueGeneratedNever();
            approval.Property(a => a.DecisionType).HasConversion<string>().HasMaxLength(32);
            approval.Property(a => a.ApproverName).HasMaxLength(200).IsRequired();
            approval.Property(a => a.ApproverEmail).HasMaxLength(320).IsRequired();
            approval.Property(a => a.ExternalReference).HasMaxLength(64).IsRequired();
            // A reference identifies exactly one request; it is how a callback
            // finds its case.
            approval.HasIndex(a => a.ExternalReference).IsUnique();
            approval.Property(a => a.Status).HasConversion<string>().HasMaxLength(32);
            approval.Property(a => a.RequestedAt).HasConversion(UtcTimestamp);
            approval.Property(a => a.RemindAt).HasConversion(UtcTimestamp);
            approval.Property(a => a.EscalateAt).HasConversion(UtcTimestamp);
            approval.Property(a => a.ExpiresAt).HasConversion(UtcTimestamp);
            approval.Property(a => a.ClosedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<ApprovalCallbackRecord>(callback =>
        {
            callback.ToTable("ApprovalCallbacks");
            callback.HasKey(c => c.Id);
            callback.Property(c => c.Id).ValueGeneratedNever();
            callback.Property(c => c.ExternalReference).HasMaxLength(64).IsRequired();
            callback.Property(c => c.ReportedOutcome).HasConversion<string>().HasMaxLength(32);
            callback.Property(c => c.DecidedBy).HasMaxLength(200).IsRequired();
            callback.Property(c => c.Outcome).HasConversion<string>().HasMaxLength(32);
            callback.Property(c => c.Detail).HasMaxLength(1000).IsRequired();
            callback.Property(c => c.ReceivedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<ApprovalFollowUp>(followUp =>
        {
            followUp.ToTable("ApprovalFollowUps");
            followUp.HasKey(f => f.Id);
            followUp.Property(f => f.Id).ValueGeneratedNever();
            followUp.Property(f => f.ExternalReference).HasMaxLength(64).IsRequired();
            followUp.Property(f => f.Kind).HasConversion<string>().HasMaxLength(32);
            followUp.Property(f => f.Recipient).HasMaxLength(200).IsRequired();
            followUp.Property(f => f.Detail).HasMaxLength(1000).IsRequired();
            followUp.Property(f => f.RecordedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<RecoveryAction>(action =>
        {
            action.ToTable("RecoveryActions");
            action.HasKey(a => a.Id);
            action.Property(a => a.Id).ValueGeneratedNever();
            action.Property(a => a.Action).HasConversion<string>().HasMaxLength(32);
            action.Property(a => a.AttentionReason).HasConversion<string>().HasMaxLength(32);
            action.Property(a => a.ActorName).HasMaxLength(200).IsRequired();
            action.Property(a => a.ActorRole).HasConversion<string>().HasMaxLength(32);
            action.Property(a => a.Reason).HasMaxLength(2000).IsRequired();
            action.Property(a => a.Outcome).HasConversion<string>().HasMaxLength(32);
            action.Property(a => a.Detail).HasMaxLength(1000).IsRequired();
            action.Property(a => a.RecordedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<AnalysisRun>(run =>
        {
            run.ToTable("AnalysisRuns");
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.Property(r => r.ResultId).HasMaxLength(80).IsRequired();
            // One result per document per case version, enforced by the
            // database as well
            // as by the aggregate, so a replay can never be recorded twice.
            run.HasIndex(r => r.ResultId).IsUnique();
            run.Property(r => r.ModelId).HasMaxLength(200).IsRequired();
            run.Property(r => r.Outcome).HasConversion<string>().HasMaxLength(32);
            run.Property(r => r.Detail).HasMaxLength(1000);
            run.Property(r => r.RecordedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<CapabilityAttempt>(attempt =>
        {
            attempt.ToTable("CapabilityAttempts");
            attempt.HasKey(a => a.Id);
            attempt.Property(a => a.Id).ValueGeneratedNever();
            attempt.Property(a => a.Capability).HasMaxLength(64).IsRequired();
            attempt.Property(a => a.Effect).HasConversion<string>().HasMaxLength(32);
            attempt.Property(a => a.CallerName).HasMaxLength(200).IsRequired();
            attempt.Property(a => a.CallerRole).HasConversion<string>().HasMaxLength(32);
            attempt.Property(a => a.Outcome).HasConversion<string>().HasMaxLength(32);
            attempt.Property(a => a.Detail).HasMaxLength(1000).IsRequired();
            attempt.Property(a => a.AttemptedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<HandoffAttempt>(attempt =>
        {
            attempt.ToTable("HandoffAttempts");
            attempt.HasKey(a => a.Id);
            attempt.Property(a => a.Id).ValueGeneratedNever();
            attempt.Property(a => a.IdempotencyKey).HasMaxLength(80).IsRequired();
            attempt.Property(a => a.Outcome).HasConversion<string>().HasMaxLength(32);
            attempt.Property(a => a.Detail).HasMaxLength(1000).IsRequired();
            attempt.Property(a => a.AttemptedAt).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<CoordinatorRun>(run =>
        {
            run.ToTable("CoordinatorRuns");
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.Property(r => r.StartedBy).HasMaxLength(200).IsRequired();
            run.Property(r => r.ActingAs).HasMaxLength(300).IsRequired();
            run.Property(r => r.ModelId).HasMaxLength(200);
            run.Property(r => r.Status).HasConversion<string>().HasMaxLength(32);
            run.Property(r => r.Outcome).HasMaxLength(2000);
            run.Property(r => r.CancellationRequestedBy).HasMaxLength(200);
            run.Property(r => r.StartedAt).HasConversion(UtcTimestamp);
            run.Property(r => r.FinishedAt).HasConversion(UtcTimestamp);
            run.Property(r => r.CancellationRequestedAt).HasConversion(UtcTimestamp);

            // The package is a structured result with a fixed shape, so it is
            // kept as one JSON value.
            run.Property(r => r.Package).HasConversion(StructuredJson.Converter<ReviewPackage?>());

            run.HasMany(r => r.Steps)
                .WithOne()
                .HasForeignKey(s => s.CoordinatorRunId)
                .OnDelete(DeleteBehavior.Cascade);
            run.Navigation(r => r.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);

            run.HasMany(r => r.Handoffs)
                .WithOne()
                .HasForeignKey(h => h.CoordinatorRunId)
                .OnDelete(DeleteBehavior.Cascade);
            run.Navigation(r => r.Handoffs).UsePropertyAccessMode(PropertyAccessMode.Field);

            run.HasIndex(r => r.Status);
        });

        modelBuilder.Entity<CoordinatorStep>(step =>
        {
            step.ToTable("CoordinatorSteps");
            step.HasKey(s => s.Id);
            step.Property(s => s.Id).ValueGeneratedNever();
            step.Property(s => s.Agent).HasMaxLength(64).IsRequired();
            step.Property(s => s.Capability).HasMaxLength(64).IsRequired();
            step.Property(s => s.Outcome).HasConversion<string>().HasMaxLength(32);
            step.Property(s => s.Detail).HasMaxLength(1000).IsRequired();
            step.Property(s => s.At).HasConversion(UtcTimestamp);
        });

        modelBuilder.Entity<SpecialistHandoff>(handoff =>
        {
            handoff.ToTable("SpecialistHandoffs");
            handoff.HasKey(h => h.Id);
            handoff.Property(h => h.Id).ValueGeneratedNever();
            handoff.Property(h => h.DocumentType).HasConversion<string>().HasMaxLength(32);
            handoff.Property(h => h.Result).HasConversion(StructuredJson.Converter<SpecialistResult>())
                .IsRequired();
            handoff.Property(h => h.At).HasConversion(UtcTimestamp);
        });

        // The outbox is not part of the case aggregate. It is linked to a case
        // only by its
        // correlation id, and it is written in the same SaveChanges as the case
        // change.
        modelBuilder.Entity<OutboxMessage>(message =>
        {
            message.ToTable("OutboxMessages");
            message.HasKey(m => m.Id);
            message.Property(m => m.Id).ValueGeneratedNever();
            message.Property(m => m.Type).HasMaxLength(64).IsRequired();
            message.Property(m => m.Payload).IsRequired();
            message.Property(m => m.IdempotencyKey).HasMaxLength(80);
            message.Property(m => m.State).HasConversion<string>().HasMaxLength(32);
            message.Property(m => m.LastError).HasMaxLength(1000);
            message.Property(m => m.CreatedAt).HasConversion(UtcTimestamp);
            message.Property(m => m.NextAttemptAt).HasConversion(UtcTimestamp);
            message.Property(m => m.ProcessedAt).HasConversion(UtcTimestamp);
            message.HasIndex(m => new { m.State, m.NextAttemptAt });
            message.HasIndex(m => m.CorrelationId);

            // At most one message of a type per case and idempotency key. Two
            // writers that both decided
            // to hand the same case off cannot both publish: the second save
            // fails as a conflict.
            message.HasIndex(m => new { m.Type, m.CorrelationId, m.IdempotencyKey }).IsUnique();
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTouchedCases();

        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (DbUpdateException exception) when (AsCaseConflict(exception) is { } conflict)
        {
            ChangeTracker.Clear();
            throw conflict;
        }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        StampTouchedCases();

        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess,
                cancellationToken);
        }
        catch (DbUpdateException exception) when (AsCaseConflict(exception) is { } conflict)
        {
            // The unit of work was built on a copy someone else has saved over.
            // It is thrown away, so
            // nothing from it can be saved later by accident and the next read
            // comes from the database.
            ChangeTracker.Clear();
            throw conflict;
        }
    }

    /// <summary>
    /// Gives every case this save touches a new concurrency stamp: a case whose
    /// own row changed, and
    /// a case that only gains or changes child rows, such as an approval
    /// callback, a piece of evidence
    /// or a candidate fact. Either way the case row is updated only if its
    /// stamp is still the one that
    /// was loaded, so two writers can never both save from the same copy of a
    /// case.
    /// </summary>
    private void StampTouchedCases()
    {
        ChangeTracker.DetectChanges();

        var touched = ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState
                    .Modified or EntityState.Deleted)
            .Select(OwningCaseId)
            .OfType<Guid>()
            .ToHashSet();

        foreach (var entry in ChangeTracker.Entries<OnboardingCase>())
        {
            if (entry.State != EntityState.Deleted && touched.Contains(entry.Entity.Id))
            {
                entry.Property<Guid>(ConcurrencyStamp).CurrentValue = Guid.NewGuid();
            }
        }
    }

    /// <summary>
    /// The two ways a concurrent writer shows up, as the one exception the
    /// application handles: the
    /// case row was saved by someone else after it was loaded, or someone else
    /// already published the
    /// contractor handoff this save was about to publish.
    /// </summary>
    private static ConcurrentCaseUpdateException? AsCaseConflict(DbUpdateException exception)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            var onboardingCase = exception.Entries.Select(entry => entry.Entity).OfType<OnboardingCase>()
                .FirstOrDefault();
            return new ConcurrentCaseUpdateException(
                $"{(onboardingCase is null ? "The case" : $"Case " +
                    $"{onboardingCase.Reference}")} was changed by someone else " +
                (
                    "after it was loaded, so nothing was saved. Look at "
                    + "the case again before retrying."
                ),
                exception);
        }

        return exception.InnerException
            is SqliteException
            {
                SqliteExtendedErrorCode: SqliteUniqueConstraint
            } unique
            && unique.Message.Contains("OutboxMessages.IdempotencyKey",
                StringComparison.Ordinal)
                ? new ConcurrentCaseUpdateException((
                    "Someone else already published the contractor "
                    + "handoff for this case, so nothing was saved."
                ),
                    exception)
            : null;
    }

    /// <summary>
    /// The case an entry belongs to: the case itself, the case its foreign key
    /// points at, or, for a
    /// child of a child such as a coordinator step, the case its parent belongs
    /// to.
    /// </summary>
    private Guid? OwningCaseId(EntityEntry entry)
    {
        if (entry.Entity is OnboardingCase onboardingCase)
        {
            return onboardingCase.Id;
        }

        foreach (var foreignKey in entry.Metadata.GetForeignKeys())
        {
            if (entry.Property(foreignKey.Properties[
                    0
                ].Name).CurrentValue is not Guid principalId)
            {
                continue;
            }

            if (foreignKey.PrincipalEntityType.ClrType
                == typeof(OnboardingCase))
            {
                return principalId;
            }

            var parent = ChangeTracker.Entries().FirstOrDefault(candidate =>
                candidate.Metadata == foreignKey.PrincipalEntityType
                && Equals(candidate.Property(foreignKey.PrincipalKey.Properties[
                            0
                        ].Name).CurrentValue,
                    principalId));

            if (parent is not null && OwningCaseId(parent) is { } caseId)
            {
                return caseId;
            }
        }

        return null;
    }
}
