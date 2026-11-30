using Microsoft.AspNetCore.Mvc.RazorPages;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages.Cases;

public class IndexModel(OnboardingCaseService onboarding) : PageModel
{
    public IReadOnlyList<OnboardingCase> Cases { get; private set; } = [];

    public IReadOnlyDictionary<string,
        Engagement> Engagements { get; private set; } =
        new Dictionary<string, Engagement>();

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Cases = await onboarding.ListCasesAsync(cancellationToken);
        Engagements = (await onboarding.ListEngagementsAsync(cancellationToken))
            .ToDictionary(engagement => engagement.EngagementId);
    }

    public string ClientFor(string engagementId) =>
        Engagements.TryGetValue(engagementId,
            out var engagement) ? engagement.ClientName : "Unknown client";
}
