using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The structured replies the fake model gives. They match what a real model
/// returns
/// for the sample documents, including the mismatch set where the statement of
/// work
/// quotes 950 and the insurance certificate expires before the engagement ends.
/// </summary>
internal static class CannedAnalyses
{
    public const string SkillsProfile =
        """
        {
          "documentType": "SkillsProfile",
          "dailyRate": null,
          "startDate": null,
          "endDate": null,
          "statedRole": "Senior .NET Engineer",
          "insuranceExpiryDate": null,
          "inconsistencies": []
        }
        """;

    public const string StatementOfWork =
        (
            "{\n  \"documentType\": \"StatementOfWork\",\n  \"dailyRate\": "
            + "\"950\",\n  \"startDate\": \"2026-11-02\",\n  \"endDate\": "
            + "\"2027-03-31\",\n  \"statedRole\": \"Senior .NET Engineer\",\n  "
            + "\"insuranceExpiryDate\": null,\n  \"inconsistencies\": [\"The "
            + "daily rate is stated once as a figure and once in words.\"]\n}"
        );

    public const string InsuranceCertificate =
        """
        {
          "documentType": "InsuranceCertificate",
          "dailyRate": null,
          "startDate": null,
          "endDate": null,
          "statedRole": null,
          "insuranceExpiryDate": "2026-12-31",
          "inconsistencies": []
        }
        """;

    /// <summary>A statement of work whose rate sits inside the engagement
    /// maximum.</summary>
    public const string StatementOfWorkAtSubmittedRate =
        """
        {
          "documentType": "StatementOfWork",
          "dailyRate": "850",
          "startDate": "2026-11-02",
          "endDate": "2027-03-31",
          "statedRole": "Senior .NET Engineer",
          "insuranceExpiryDate": null,
          "inconsistencies": []
        }
        """;

    /// <summary>Insurance that runs past the engagement end date.</summary>
    public const string InsuranceCertificateValid =
        """
        {
          "documentType": "InsuranceCertificate",
          "dailyRate": null,
          "startDate": null,
          "endDate": null,
          "statedRole": null,
          "insuranceExpiryDate": "2027-06-30",
          "inconsistencies": []
        }
        """;

    public const string Malformed =
        (
            "Sure! Here is what I found in the document: the rate looks "
            + "like 950 a day."
        );

    /// <summary>Shape is fine, but nothing was extracted, so the result cannot
    /// be used.</summary>
    public const string Incomplete =
        """
        {
          "documentType": "StatementOfWork",
          "dailyRate": null,
          "startDate": null,
          "endDate": null,
          "statedRole": null,
          "insuranceExpiryDate": null,
          "inconsistencies": []
        }
        """;

    /// <summary>Picks a reply from the document text the fake client was
    /// handed.</summary>
    public static Func<string, string>
        ForMismatchCase() => documentText => Match(documentText) switch
    {
        DocumentType.SkillsProfile => SkillsProfile,
        DocumentType.StatementOfWork => StatementOfWork,
        _ => InsuranceCertificate
    };

    public static Func<string, string> ForCleanCase() => documentText => Match(documentText) switch
    {
        DocumentType.SkillsProfile => SkillsProfile,
        DocumentType.StatementOfWork => StatementOfWorkAtSubmittedRate,
        _ => InsuranceCertificateValid
    };

    public static Func<string, string> Always(string reply) => _ => reply;

    private static DocumentType Match(string documentText)
    {
        if (documentText.Contains("skills-profile",
            StringComparison.OrdinalIgnoreCase))
        {
            return DocumentType.SkillsProfile;
        }

        return documentText.Contains("statement-of-work",
            StringComparison.OrdinalIgnoreCase)
            ? DocumentType.StatementOfWork
            : DocumentType.InsuranceCertificate;
    }
}
