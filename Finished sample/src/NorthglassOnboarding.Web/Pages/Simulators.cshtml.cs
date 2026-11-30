using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Infrastructure.Approvals;
using NorthglassOnboarding.Infrastructure.Contractors;

namespace NorthglassOnboarding.Web.Pages;

// Switches the local contractor registry simulator between behaviours while the
// application
// runs, and plays the approvers in the approval platform simulator. Approval
// answers travel
// back to the application over HTTP, through the same callback endpoint a real
// platform uses.
public class SimulatorsModel(LocalContractorRegistry contractorRegistry,
    LocalApprovalGateway approvalPlatform,
    IHttpClientFactory httpClientFactory,
    OnboardingCaseService onboarding) : PageModel
{
    public const string CallbackPath = "/api/approvals/callback";

    public static IReadOnlyList<(ContractorRegistryMode Mode,
        string Description)> Modes { get; } =
    [
        (ContractorRegistryMode.Normal, "Answers straight away."),
        (ContractorRegistryMode.Slow,
            "Waits for the delay below before every handoff call, then answers."),
        (ContractorRegistryMode.Unavailable,
            "Refuses every handoff call. Nothing is created."),
        (ContractorRegistryMode.AmbiguousTimeout,
            "Creates the contractor, then times out as if the answer were lost.")
    ];

    public ContractorRegistryMode CurrentMode => contractorRegistry.Mode;

    public TimeSpan CurrentSlowDelay => contractorRegistry.SlowDelay;

    public IReadOnlyList<SimulatedContractor>
        CreatedContractors { get; private set; } = [];

    /// <summary>Every request the approval platform simulator holds, newest
    /// first.</summary>
    public IReadOnlyList<SimulatedApproval>
        ApprovalRequests { get; private set; } = [];

    /// <summary>The cases the approval requests belong to, as the application
    /// holds them now.</summary>
    public IReadOnlyDictionary<Guid,
        OnboardingCase?> CasesNow { get; private set; } = new Dictionary<Guid,
            OnboardingCase?>();

    [BindProperty]
    [Display(
        Name = "Mode"
    )]
    public ContractorRegistryMode SelectedMode { get; set; }

    [BindProperty]
    [Range(
        0,
        60
    )]
    [Display(
        Name = "Slow delay (seconds)"
    )]
    public int SlowDelaySeconds { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    /// <summary>How many contractors the registry holds for a key. More than
    /// one is a duplicate.</summary>
    public int RecordsWithKey(string idempotencyKey) =>
        CreatedContractors.Count(contractor => contractor.IdempotencyKey == idempotencyKey);

    /// <summary>True when the case has moved past the version the request was
    /// made for, so an answer now is stale.</summary>
    public bool HasMovedOn(SimulatedApproval request) =>
        CasesNow.GetValueOrDefault(request.Request.CaseId) is { } current
        && (current.Version != request.Request.CaseVersion || current.Status
            != OnboardingStatus.AwaitingApproval);

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        SelectedMode = contractorRegistry.Mode;
        SlowDelaySeconds = (int)contractorRegistry.SlowDelay.TotalSeconds;
        await LoadAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            await LoadAsync(cancellationToken);
            return Page();
        }

        contractorRegistry.Configure(SelectedMode,
            TimeSpan.FromSeconds(SlowDelaySeconds));
        StatusMessage =
            $"The contractor registry simulator is now {SelectedMode}.";

        return RedirectToPage();
    }

    public Task<IActionResult> OnPostApproveAsync(string reference,
        CancellationToken cancellationToken) =>
        DeliverAsync(reference,
            "approved",
            client =>
            approvalPlatform.AnswerAsync(reference,
                ApprovalOutcome.Approved,
                client,
                CallbackUri,
                cancellationToken));

    public Task<IActionResult> OnPostRejectApprovalAsync(string reference,
        CancellationToken cancellationToken) =>
        DeliverAsync(reference,
            "rejected",
            client =>
            approvalPlatform.AnswerAsync(reference,
                ApprovalOutcome.Rejected,
                client,
                CallbackUri,
                cancellationToken));

    public Task<IActionResult> OnPostDeliverAgainAsync(string reference,
        CancellationToken cancellationToken) =>
        DeliverAsync(reference,
            "delivered again",
            client =>
            approvalPlatform.DeliverAgainAsync(reference,
                client,
                CallbackUri,
                cancellationToken));

    private Uri CallbackUri => new($"{Request.Scheme}://{Request.Host}{CallbackPath}");

    private async Task<IActionResult> DeliverAsync(string reference,
        string what,
        Func<HttpClient, Task<SimulatedDelivery>> deliver)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            var delivery = await deliver(client);
            StatusMessage =
                $"{reference} {what}. The callback endpoint answered HTTP {delivery.StatusCode}: " +
                    $"{delivery.Response}";
        }
        catch (Exception exception) when (exception
            is InvalidOperationException or KeyNotFoundException
                or HttpRequestException)
        {
            StatusMessage = $"{reference}: {exception.Message}";
        }

        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        CreatedContractors = contractorRegistry.CreatedContractors;
        ApprovalRequests = [.. approvalPlatform.Requests.Reverse()];

        var cases = new Dictionary<Guid, OnboardingCase?>();
        foreach (var caseId in ApprovalRequests.Select(request => request.Request.CaseId).Distinct())
        {
            cases[
                caseId
            ] = await onboarding.FindCaseAsync(caseId,
                cancellationToken);
        }

        CasesNow = cases;
    }
}
