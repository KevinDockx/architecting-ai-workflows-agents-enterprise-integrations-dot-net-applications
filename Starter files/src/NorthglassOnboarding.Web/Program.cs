using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

// The onboarding application owns onboarding state, so it keeps its own
// database.
builder.Services.AddOnboardingInfrastructure(builder.Configuration.GetConnectionString("OnboardingDatabase")
    ?? throw new InvalidOperationException("Connection string 'OnboardingDatabase' is missing."));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<OnboardingCaseService>();

var app = builder.Build();

await app.Services.InitializeOnboardingDatabaseAsync();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();

    // Locally the demo runs over plain HTTP, so it needs no development
    // certificate.
    app.UseHttpsRedirection();
}

app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
