using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

internal static class TestRequests
{
    public const string EngagementId = "ENG-4471";

    public static SubmitOnboardingCaseRequest ThreeDocumentRequest(decimal agreedRate = 850m) =>
        new(SubcontractorFullName: "Ida Fernqvist",
            SubcontractorCompanyName: "Fernqvist Software AB",
            SubcontractorEmail: "ida@fernqvist.example",
            EngagementId: EngagementId,
            ProposedRole: "Senior .NET Engineer",
            AgreedRate: agreedRate,
            StartDate: new DateOnly(2026,
                11,
                2),
            EndDate: new DateOnly(2027,
                3,
                31),
            Documents:
            [
                new NewSupportingDocument("skills-profile.txt",
                    DocumentType.SkillsProfile,
                    "Twelve years of .NET delivery."),
                new NewSupportingDocument("statement-of-work.txt",
                    DocumentType.StatementOfWork,
                    "Daily rate: EUR 850."),
                new NewSupportingDocument("insurance-certificate.txt",
                    DocumentType.InsuranceCertificate,
                    "Valid until 2027-06-30.")
            ]);

    /// <summary>The mismatch-case subcontractor, who is already in the
    /// contractor registry.</summary>
    public static SubmitOnboardingCaseRequest
        AlreadyRegisteredSubcontractorRequest() =>
        ThreeDocumentRequest() with
        {
            SubcontractorFullName = "Rasmus Tolvanen",
            SubcontractorCompanyName = "Tolvanen Consulting Oy",
            SubcontractorEmail = "rasmus@tolvanen.example"
        };
}
