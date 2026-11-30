namespace NorthglassOnboarding.Application.Contractors;

/// <summary>The contractor registry refused the call or could not be reached.
/// Nothing was created.</summary>
public sealed class ContractorRegistryUnavailableException(string message) : Exception(message);
