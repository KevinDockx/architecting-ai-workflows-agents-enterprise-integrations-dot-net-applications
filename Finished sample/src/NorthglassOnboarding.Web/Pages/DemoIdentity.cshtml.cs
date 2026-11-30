using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Web.Identity;

namespace NorthglassOnboarding.Web.Pages;

// The "Acting as" selector posts here. It is the demo's sign-in, and the only
// request that
// can say who is acting. Outside Development there is no DemoCallerContext, so
// it does nothing.
public class DemoIdentityModel(ICallerContext callerContext) : PageModel
{
    public IActionResult OnGet() => NotFound();

    public IActionResult OnPost(string? caller,
        string? returnUrl)
    {
        if (callerContext is not DemoCallerContext demo)
        {
            return NotFound();
        }

        if (KnownCallers.Find(caller) is not { } chosen)
        {
            return BadRequest();
        }

        demo.SwitchTo(chosen);
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage("/Index");
    }
}
