using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages.Cases;

// The user interface. The reviewer reads every document on this page and
// compares it with the submitted form by eye. Every decision goes through
// OnboardingCaseService, which decides what happens to a case.
public class DetailsModel(OnboardingCaseService onboarding) : PageModel
{
    public OnboardingCase Case { get; private set; } = default!;

    public Engagement? Engagement { get; private set; }

    [BindProperty]
    [Required]
    [StringLength(
        200
    )]
    [Display(
        Name = "Reviewer"
    )]
    public string ReviewedBy { get; set; } = "Dana Okafor (operations)";

    [BindProperty]
    [StringLength(
        2000
    )]
    [Display(
        Name = "Notes"
    )]
    public string? Notes { get; set; }

    public IReadOnlyList<SupportingDocument> OrderedDocuments =>
        [.. Case.Documents.OrderBy(document => document.DocumentType)];

    public IReadOnlyList<ReviewDecision> OrderedDecisions =>
        [.. Case.Decisions.OrderBy(decision => decision.DecidedAt)];

    public bool CanBeginReview => Case.Status == OnboardingStatus.Submitted;

    public bool CanDecide => Case.Status == OnboardingStatus.NeedsReview;

    public bool CanReject => Case.Status is OnboardingStatus.Submitted
        or OnboardingStatus.NeedsReview;

    public async Task<IActionResult> OnGetAsync(Guid id,
        CancellationToken cancellationToken) =>
        await LoadAsync(id,
            cancellationToken) ? Page() : NotFound();

    public Task<IActionResult> OnPostBeginReviewAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.BeginReviewAsync(id,
                ReviewedBy,
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostAcceptAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.AcceptAsync(id,
                ReviewedBy,
                Notes,
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostRejectAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.RejectAsync(id,
                ReviewedBy,
                Notes,
                cancellationToken),
            cancellationToken);

    private async Task<IActionResult> DecideAsync(Guid id,
        Func<Task> decision,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return await LoadAsync(id,
                cancellationToken) ? Page() : NotFound();
        }

        try
        {
            await decision();
        }
        catch (InvalidOnboardingTransitionException exception)
        {
            ModelState.AddModelError(string.Empty,
                exception.Message);
            return await LoadAsync(id,
                cancellationToken) ? Page() : NotFound();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }

        return RedirectToPage("/Cases/Details",
            new { id });
    }

    private async Task<bool> LoadAsync(Guid id,
        CancellationToken cancellationToken)
    {
        var onboardingCase = await onboarding.FindCaseAsync(id,
            cancellationToken);
        if (onboardingCase is null)
        {
            return false;
        }

        Case = onboardingCase;
        Engagement = await onboarding.FindEngagementAsync(onboardingCase.EngagementId,
            cancellationToken);
        return true;
    }
}
