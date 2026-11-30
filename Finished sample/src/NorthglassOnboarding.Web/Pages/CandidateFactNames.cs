using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages;

public static class CandidateFactNames
{
    public static string Display(CandidateFactType factType) => factType switch
    {
        CandidateFactType.DetectedDocumentType => "Detected document type",
        CandidateFactType.DailyRate => "Daily rate",
        CandidateFactType.StartDate => "Start date",
        CandidateFactType.EndDate => "End date",
        CandidateFactType.StatedRole => "Stated role",
        CandidateFactType.InsuranceExpiryDate => "Insurance expiry date",
        _ => "Observation"
    };
}
