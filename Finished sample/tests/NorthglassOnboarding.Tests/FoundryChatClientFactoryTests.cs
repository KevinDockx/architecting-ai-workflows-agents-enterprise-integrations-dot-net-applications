using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Infrastructure.Analysis;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The application has to start with no Foundry settings at all, and only say
/// so when
/// an analysis is actually asked for.
/// </summary>
public class FoundryChatClientFactoryTests
{
    [Theory]
    [InlineData(
        null,
        "gpt-4.1-mini",
        "Foundry:Endpoint"
    )]
    [InlineData(
        "https://northglass.services.ai.azure.com",
        null,
        "Foundry:DeploymentName"
    )]
    public void MissingSettings_FailWithAMessageThatNamesTheSetting(string? endpoint,
        string? deployment,
        string expectedKey)
    {
        var options = new FoundryOptions
        {
            Endpoint = endpoint,
            DeploymentName = deployment,
            ApiKey = "not-a-real-key"
        };

        var exception = Assert.Throws<DocumentAnalysisUnavailableException>(() => FoundryChatClientFactory
            .Create(options));

        Assert.Contains(expectedKey,
            exception.Message);
        Assert.Contains("user-secrets",
            exception.Message);
        Assert.Contains(expectedKey.Replace(":",
            "__",
            StringComparison.Ordinal),
            exception.Message);
    }

    [Fact]
    public void AMissingApiKey_IsOnlyRequiredWhenTheApiKeyCredentialIsChosen()
    {
        var options = new FoundryOptions
        {
            Endpoint = "https://northglass.services.ai.azure.com",
            DeploymentName = "gpt-4.1-mini",
            Credential = FoundryCredentialKind.ApiKey
        };

        var exception = Assert.Throws<DocumentAnalysisUnavailableException>(() => FoundryChatClientFactory
            .Create(options));

        Assert.Contains("Foundry:ApiKey",
            exception.Message);
    }
}
