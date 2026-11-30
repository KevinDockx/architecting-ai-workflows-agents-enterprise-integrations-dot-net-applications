using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Identity;
using Microsoft.Extensions.AI;
using NorthglassOnboarding.Application.Analysis;
using OpenAI;

namespace NorthglassOnboarding.Infrastructure.Analysis;

/// <summary>
/// Builds the chat client the application talks to. This is the only place that
/// knows
/// a model is reached over HTTP with the OpenAI SDK. Everything above it sees
/// an
/// <see cref="IChatClient"/>, so swapping the provider is a composition change.
/// </summary>
internal static class FoundryChatClientFactory
{
    private const string OpenAiPathSuffix = "/openai/v1";

    /// <summary>The scope a Microsoft Foundry resource expects for a token
    /// credential.</summary>
    private const string TokenScope = "https://ai.azure.com/.default";

    public static IChatClient Create(FoundryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var endpoint = Require(options.Endpoint,
            $"{FoundryOptions.SectionName}:{nameof(FoundryOptions.Endpoint)}");
        var deployment = Require(options.DeploymentName,
            $"{FoundryOptions.SectionName}:{nameof(FoundryOptions.DeploymentName)}");

        var clientOptions = new OpenAIClientOptions { Endpoint =
            NormalizeEndpoint(endpoint) };

        // The token-credential constructor is still marked experimental in
        // OpenAI 2.14.0.
        // It is the documented way to reach Foundry with Entra ID, so it is
        // opted into
        // deliberately and in one place rather than suppressed across the
        // project.
#pragma warning disable OPENAI001
        var client = options.Credential switch
        {
            FoundryCredentialKind.AzureIdentity =>
                new OpenAIClient(new BearerTokenPolicy(new DefaultAzureCredential(),
                    TokenScope),
                    clientOptions),
            _ => new OpenAIClient(new ApiKeyCredential(Require(options.ApiKey,
                $"{FoundryOptions.SectionName}:{nameof(FoundryOptions.ApiKey)}")),
                clientOptions)
        };
#pragma warning restore OPENAI001

        return client.GetChatClient(deployment).AsIChatClient();
    }

    private static string Require(string? value,
        string key) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new DocumentAnalysisUnavailableException($"Document analysis is not configured: '" +
                $"{key}' has no value. Set it with " +
                $"\"dotnet user-secrets set {key} <value>\" or the environment variable " +
                $"{key.Replace(":", "__", StringComparison.Ordinal)}, then run the analysis again.")
            : value.Trim();

    private static Uri NormalizeEndpoint(string endpoint)
    {
        var trimmed = endpoint.TrimEnd('/');

        return trimmed.EndsWith(OpenAiPathSuffix,
            StringComparison.OrdinalIgnoreCase)
            ? new Uri($"{trimmed}/")
            : new Uri($"{trimmed}{OpenAiPathSuffix}/");
    }
}
