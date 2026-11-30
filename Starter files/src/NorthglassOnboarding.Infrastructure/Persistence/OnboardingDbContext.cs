using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Persistence;

public sealed class OnboardingDbContext(DbContextOptions<OnboardingDbContext> options) : DbContext(options)
{
    private const string TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffffffZ";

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
    }
}
