namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Everything an engagement manager types into the submission form, plus the
/// plain-text documents that come with it.
/// </summary>
public sealed record SubmitOnboardingCaseRequest(string SubcontractorFullName,
    string SubcontractorCompanyName,
    string SubcontractorEmail,
    string EngagementId,
    string ProposedRole,
    decimal AgreedRate,
    DateOnly StartDate,
    DateOnly EndDate,
    string SubmittedBy,
    IReadOnlyList<NewSupportingDocument> Documents);

public sealed record NewSupportingDocument(string FileName,
    DocumentType DocumentType,
    string TextContent);
