namespace NorthglassOnboarding.Infrastructure.Analysis;

/// <summary>
/// Where the model lives and how we are allowed to talk to it. None of this
/// belongs in
/// code: it comes from appsettings, user secrets or environment variables,
/// which is what
/// lets the same build run against a different deployment without a recompile.
/// </summary>
public sealed class FoundryOptions
{
    public const string SectionName = "Foundry";

    /// <summary>
    /// The Foundry endpoint. Either the resource root or the full OpenAI v1
    /// path works;
    /// the factory appends "/openai/v1/" when it is missing.
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>The model deployment name, used as the model identifier on the
    /// request.</summary>
    public string? DeploymentName { get; set; }

    public string? ApiKey { get; set; }

    public FoundryCredentialKind Credential { get; set; } =
        FoundryCredentialKind.ApiKey;
}

public enum FoundryCredentialKind
{
    ApiKey,
    AzureIdentity
}
