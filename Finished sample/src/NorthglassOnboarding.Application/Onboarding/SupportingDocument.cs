namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// A document attached to an onboarding case. Documents are plain text, so
/// nothing
/// in this solution has to parse a binary format to show the content to a
/// reviewer.
/// </summary>
public sealed class SupportingDocument
{
    private SupportingDocument()
    {
    }

    internal SupportingDocument(Guid onboardingCaseId,
        string fileName,
        DocumentType documentType,
        string textContent,
        DateTimeOffset uploadedAt)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        FileName = Guard.NotBlank(fileName);
        DocumentType = documentType;
        TextContent = Guard.NotBlank(textContent);
        UploadedAt = uploadedAt;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public DocumentType DocumentType { get; private set; }

    public string TextContent { get; private set; } = string.Empty;

    public DateTimeOffset UploadedAt { get; private set; }
}
