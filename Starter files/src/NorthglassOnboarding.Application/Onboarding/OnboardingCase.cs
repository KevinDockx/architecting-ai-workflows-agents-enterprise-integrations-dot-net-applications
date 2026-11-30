namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// The aggregate root. The onboarding application owns onboarding state, so
/// every status change goes through a method on this class and bumps
/// <see cref="Version"/>.
/// </summary>
public sealed class OnboardingCase
{
    private readonly List<SupportingDocument> _documents = [];
    private readonly List<ReviewDecision> _decisions = [];

    private OnboardingCase()
    {
    }

    private OnboardingCase(string reference,
        SubmitOnboardingCaseRequest request,
        DateTimeOffset submittedAt)
    {
        if (request.Documents.Count == 0)
        {
            throw new ArgumentException("An onboarding request needs at least one supporting document.",
                nameof(request));
        }

        if (request.EndDate < request.StartDate)
        {
            throw new ArgumentException("The end date cannot be earlier than the start date.",
                nameof(request));
        }

        Id = Guid.NewGuid();
        Reference = Guard.NotBlank(reference);
        SubcontractorFullName = Guard.NotBlank(request.SubcontractorFullName);
        SubcontractorCompanyName = Guard.NotBlank(request.SubcontractorCompanyName);
        SubcontractorEmail = Guard.NotBlank(request.SubcontractorEmail);
        EngagementId = Guard.NotBlank(request.EngagementId);
        ProposedRole = Guard.NotBlank(request.ProposedRole);
        AgreedRate = Guard.Positive(request.AgreedRate);
        StartDate = request.StartDate;
        EndDate = request.EndDate;
        Status = OnboardingStatus.Submitted;
        Version = 1;
        CreatedAt = submittedAt;
        CreatedBy = Guard.NotBlank(request.SubmittedBy);
        UpdatedAt = submittedAt;

        foreach (var document in request.Documents)
        {
            _documents.Add(new SupportingDocument(Id,
                document.FileName,
                document.DocumentType,
                document.TextContent,
                submittedAt));
        }
    }

    public Guid Id { get; private set; }

    public string Reference { get; private set; } = string.Empty;

    public string SubcontractorFullName { get; private set; } = string.Empty;

    public string SubcontractorCompanyName { get; private set; } = string.Empty;

    public string SubcontractorEmail { get; private set; } = string.Empty;

    public string EngagementId { get; private set; } = string.Empty;

    public string ProposedRole { get; private set; } = string.Empty;

    public decimal AgreedRate { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public OnboardingStatus Status { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<SupportingDocument> Documents => _documents;

    public IReadOnlyList<ReviewDecision> Decisions => _decisions;

    public static OnboardingCase Submit(string reference,
        SubmitOnboardingCaseRequest request,
        DateTimeOffset submittedAt)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new OnboardingCase(reference,
            request,
            submittedAt);
    }

    /// <summary>
    /// An operations reviewer picks the case up and starts reading the
    /// documents.
    /// </summary>
    public void BeginReview(string reviewer,
        DateTimeOffset at)
    {
        RequireStatus(nameof(BeginReview),
            OnboardingStatus.Submitted);

        Status = OnboardingStatus.NeedsReview;
        RecordDecision(DecisionOutcome.Pending,
            reviewer,
            at,
            "Manual review started.");
        RecordStateChange(at);
    }

    public void Accept(string reviewer,
        string? notes,
        DateTimeOffset at)
    {
        RequireStatus(nameof(Accept),
            OnboardingStatus.NeedsReview);

        Status = OnboardingStatus.Completed;
        RecordDecision(DecisionOutcome.Accepted,
            reviewer,
            at,
            notes);
        RecordStateChange(at);
    }

    public void Reject(string reviewer,
        string? notes,
        DateTimeOffset at)
    {
        RequireStatus(nameof(Reject),
            OnboardingStatus.Submitted,
            OnboardingStatus.NeedsReview);

        Status = OnboardingStatus.Rejected;
        RecordDecision(DecisionOutcome.Rejected,
            reviewer,
            at,
            notes);
        RecordStateChange(at);
    }

    private void RecordDecision(DecisionOutcome outcome,
        string reviewer,
        DateTimeOffset at,
        string? notes)
    {
        _decisions.Add(new ReviewDecision(Id,
            DecisionType.Review,
            outcome,
            reviewer,
            at,
            notes));
    }

    private void RecordStateChange(DateTimeOffset at)
    {
        Version++;
        UpdatedAt = at;
    }

    private void RequireStatus(string action,
        params OnboardingStatus[] allowed)
    {
        if (!allowed.Contains(Status))
        {
            throw new InvalidOnboardingTransitionException(Reference,
                Status,
                action);
        }
    }
}
