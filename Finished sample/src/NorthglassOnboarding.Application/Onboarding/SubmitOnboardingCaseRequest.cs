namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Everything typed into the submission form, plus the plain-text documents
/// that come
/// with it. Who is asking is deliberately not part of it: the requester is the
/// caller the
/// host identified, so a request cannot name its own requester and slip past
/// the
/// requester-is-not-approver rule.
/// </summary>
public sealed record SubmitOnboardingCaseRequest(string SubcontractorFullName,
    string SubcontractorCompanyName,
    string SubcontractorEmail,
    string EngagementId,
    string ProposedRole,
    decimal AgreedRate,
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyList<NewSupportingDocument> Documents);

public sealed record NewSupportingDocument(string FileName,
    DocumentType DocumentType,
    string TextContent);
