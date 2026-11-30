using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages.Cases;

public class SubmitModel(OnboardingCaseService onboarding,
    ICallerContext callerContext) : PageModel
{
    private const int MaximumDocumentBytes = 64 * 1024;

    [BindProperty]
    public InputModel Input { get; set; } = new();

    /// <summary>Who the case will record as its requester. It comes from the
    /// caller context, never from the form.</summary>
    public Caller? Requester => callerContext.Current;

    public IReadOnlyList<SelectListItem>
        EngagementOptions { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadEngagementsAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadEngagementsAsync(cancellationToken);

        var documents = new List<NewSupportingDocument>();
        await AddDocumentAsync(documents,
            Input.SkillsProfile,
            DocumentType.SkillsProfile,
            nameof(Input.SkillsProfile),
            cancellationToken);
        await AddDocumentAsync(documents,
            Input.StatementOfWork,
            DocumentType.StatementOfWork,
            nameof(Input.StatementOfWork),
            cancellationToken);
        await AddDocumentAsync(documents,
            Input.InsuranceCertificate,
            DocumentType.InsuranceCertificate,
            nameof(Input.InsuranceCertificate),
            cancellationToken);

        if (Input.StartDate is { } start && Input.EndDate is { } end && end
            < start)
        {
            ModelState.AddModelError($"Input.{nameof(Input.EndDate)}",
                "The end date cannot be earlier than the start date.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var request = new SubmitOnboardingCaseRequest(Input.SubcontractorFullName,
            Input.SubcontractorCompanyName,
            Input.SubcontractorEmail,
            Input.EngagementId,
            Input.ProposedRole,
            Input.AgreedRate,
            Input.StartDate!.Value,
            Input.EndDate!.Value,
            documents);

        OnboardingCase onboardingCase;
        try
        {
            onboardingCase = await onboarding.SubmitForAnalysisAsync(request,
                cancellationToken);
        }
        catch (DecisionRefusedException exception)
        {
            ModelState.AddModelError(string.Empty,
                exception.Message);
            return Page();
        }

        return RedirectToPage("/Cases/Details",
            new { id = onboardingCase.Id });
    }

    private async Task LoadEngagementsAsync(CancellationToken cancellationToken)
    {
        var engagements = await onboarding.ListEngagementsAsync(cancellationToken);
        EngagementOptions = engagements
            .Select(engagement => new SelectListItem($"{engagement.EngagementId} - " +
                $"{engagement.ClientName} ({engagement.AllowedRole})",
                engagement.EngagementId))
            .ToList();
    }

    private async Task AddDocumentAsync(List<NewSupportingDocument> documents,
        IFormFile? file,
        DocumentType documentType,
        string fieldName,
        CancellationToken cancellationToken)
    {
        var key = $"Input.{fieldName}";

        if (file is null || file.Length == 0)
        {
            ModelState.AddModelError(key,
                "Attach a plain-text document.");
            return;
        }

        if (!file.FileName.EndsWith(".txt",
            StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(key,
                "Only plain-text .txt documents are accepted.");
            return;
        }

        if (file.Length > MaximumDocumentBytes)
        {
            ModelState.AddModelError(key,
                "The document is larger than 64 KB.");
            return;
        }

        using var reader = new StreamReader(file.OpenReadStream());
        var text = await reader.ReadToEndAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(text))
        {
            ModelState.AddModelError(key,
                "The document is empty.");
            return;
        }

        documents.Add(new NewSupportingDocument(Path.GetFileName(file.FileName),
            documentType,
            text));
    }

    public sealed class InputModel
    {
        [Required]
        [StringLength(
            200
        )]
        [Display(
            Name = "Subcontractor full name"
        )]
        public string SubcontractorFullName { get; set; } = string.Empty;

        [Required]
        [StringLength(
            200
        )]
        [Display(
            Name = "Company name"
        )]
        public string SubcontractorCompanyName { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        [StringLength(
            320
        )]
        [Display(
            Name = "Email address"
        )]
        public string SubcontractorEmail { get; set; } = string.Empty;

        [Required]
        [Display(
            Name = "Engagement"
        )]
        public string EngagementId { get; set; } = string.Empty;

        [Required]
        [StringLength(
            200
        )]
        [Display(
            Name = "Proposed role"
        )]
        public string ProposedRole { get; set; } = string.Empty;

        [Range(
            1,
            100000
        )]
        [Display(
            Name = "Agreed daily rate"
        )]
        public decimal AgreedRate { get; set; }

        [Required]
        [DataType(
            DataType.Date
        )]
        [Display(
            Name = "Start date"
        )]
        public DateOnly? StartDate { get; set; }

        [Required]
        [DataType(
            DataType.Date
        )]
        [Display(
            Name = "End date"
        )]
        public DateOnly? EndDate { get; set; }

        [Display(
            Name = "Skills profile (.txt)"
        )]
        public IFormFile? SkillsProfile { get; set; }

        [Display(
            Name = "Statement of work (.txt)"
        )]
        public IFormFile? StatementOfWork { get; set; }

        [Display(
            Name = "Insurance certificate (.txt)"
        )]
        public IFormFile? InsuranceCertificate { get; set; }
    }
}
