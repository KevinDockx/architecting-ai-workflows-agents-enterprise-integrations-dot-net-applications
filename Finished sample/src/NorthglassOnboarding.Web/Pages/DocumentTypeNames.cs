using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages;

public static class DocumentTypeNames
{
    public static string Display(DocumentType documentType) => documentType switch
    {
        DocumentType.SkillsProfile => "Skills profile",
        DocumentType.StatementOfWork => "Statement of work",
        DocumentType.InsuranceCertificate => "Insurance certificate",
        _ => "Unknown document"
    };
}
