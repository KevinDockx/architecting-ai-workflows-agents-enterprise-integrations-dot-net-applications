# Azure setup for the course

Run this setup once before following the model-call demos in *Architecting AI Workflows,
Agents, and Enterprise Integrations for .NET Applications*. You can prepare it while
exploring the starter solution. The starter application itself runs without Azure.

Knowing how to work with Microsoft Foundry is a prerequisite. This setup supplies the
resources used by the demos; it isn't a walkthrough of Foundry administration.

## What gets created

| Resource | Name |
| --- | --- |
| Resource group | `rg-northglass-<suffix>` |
| Foundry resource (`Microsoft.CognitiveServices/accounts`, kind `AIServices`, SKU `S0`) | `ai-northglass-<suffix>` |
| Model deployment (`gpt-5-mini`, version `2025-08-07`, `GlobalStandard`) | `chat-northglass-<suffix>` |

Every resource name ends with the same hyphen followed by six lowercase letters or
digits. The script generates the suffix, or you can supply one with `-Suffix abc123`.
It refuses to reuse an existing resource group. If a globally unique Foundry name is
unavailable, clean up the partial group and run again with a different suffix.

No Azure database, Storage account, Service Bus namespace, hosted application, Foundry
project, or hosted agent service is needed. SQLite, the integration simulators, the
workflow worker, and the Microsoft Agent Framework coordinator run locally. The
coordinator uses the same model deployment as document analysis.

## Prerequisites

- An Azure public-cloud subscription with permission to create resource groups, Foundry
  resources, and model deployments, and to read the resource's API keys. Contributor at
  subscription scope normally covers these operations, subject to your organization's
  policies. No role assignments are created.
- `Microsoft.CognitiveServices` already registered in that subscription. If it isn't,
  ask your administrator. The script does not register providers or change subscription
  settings.
- Access and sufficient quota for `gpt-5-mini` version `2025-08-07`, with
  `GlobalStandard` deployment capacity in the selected region. Availability is
  subscription- and region-dependent.
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli), signed in with
  `az login`, and Windows PowerShell 5.1 or PowerShell 7.
- The .NET SDK required by the starter's `global.json`, for the user-secrets commands.

The local application needs to reach the resource's public endpoint. A policy that
requires private networking or disables API keys needs an administrator-approved
alternative; the script does not weaken those policies.

The script pins the model family used for the course's recording validation. Check the
[model lifecycle](https://learn.microsoft.com/azure/foundry/openai/concepts/model-retirements)
before provisioning, especially if you take the course later. Availability and lifecycle
dates can change. A retired model requires
an updated, compatible deployment; changing only the deployment's name doesn't replace
the underlying model version.

## Create the resources

Open PowerShell in the folder containing `NorthglassOnboarding.sln`. List your
subscriptions without changing the active CLI subscription:

```powershell
az account list --query "[?state=='Enabled'].{Name:name,Id:id}" --output table
```

Copy the ID of the subscription you intend to use, then run:

```powershell
$azure = .\azure\Provision-CourseAzure.ps1 -SubscriptionId "<subscription-id>"
$azure | Format-List
```

Keep this terminal open for the configuration step below. Provisioning can take several
minutes. The script prints the subscription and resource names, waits for provisioning,
and returns the endpoint and deployment name. It never retrieves or prints an API key.
It passes the subscription explicitly on every Azure CLI call; it does not run
`az account set` or modify existing resources.

The default region is `eastus2`, with a capacity allocation of `10`. You can choose a
region where your subscription has the required model and quota:

```powershell
$azure = .\azure\Provision-CourseAzure.ps1 `
    -SubscriptionId "<subscription-id>" -Location "eastus2" -Capacity 10
```

To inspect the planned names without creating anything, add `-WhatIf`. This still
checks your login, subscription, provider registration, and whether the group exists.
Do not use the empty result of a `-WhatIf` run for the configuration step.

`GlobalStandard` is pay-per-token, not provisioned throughput. Model requests cost
money. Capacity is a rate-limit allocation, **not a spending limit**. This script
doesn't create a billing budget or guarantee a particular course cost. Check
[current pricing](https://azure.microsoft.com/pricing/details/cognitive-services/openai-service/)
and monitor your usage; stop the local application when you aren't using it.

## Configure the application's user secrets

The `Foundry` section in `appsettings.json` has an empty endpoint and deployment name
on purpose. The real endpoint, deployment name, and API key belong in **user secrets
on your machine**, not in source control. Leave the placeholders in `appsettings.json`
unchanged.

Run this in the same PowerShell terminal after provisioning:

```powershell
$apiKey = az cognitiveservices account keys list `
    --name $azure.FoundryAccountName `
    --resource-group $azure.ResourceGroupName `
    --subscription $azure.SubscriptionId `
    --query key1 --output tsv --only-show-errors
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($apiKey)) {
    throw "Could not retrieve the Foundry API key. Check your permissions."
}

$settings = @{
    "Foundry:Endpoint" = $azure.Endpoint
    "Foundry:DeploymentName" = $azure.DeploymentName
    "Foundry:Credential" = "ApiKey"
    "Foundry:ApiKey" = $apiKey.Trim()
}
try {
    $settings | ConvertTo-Json | dotnet user-secrets set --id "northglass-onboarding"
    if ($LASTEXITCODE -ne 0) {
        throw "Could not save the Foundry user secrets."
    }
}
finally {
    Remove-Variable apiKey, settings
}
```

The key is captured in memory and sent to .NET over standard input, so it isn't a
literal in your command history or printed as command output. Don't run
`dotnet user-secrets list` on a shared screen: it displays secret values.

`northglass-onboarding` is the `UserSecretsId` already used by the web project from
*Calling the model from the onboarding application* onward. The explicit `--id` lets
you prepare the secrets while still using the pre-AI starter, whose project doesn't
yet consume them. Don't run `user-secrets init` with a different ID. These settings
remain available when you move to later module snapshots.

User secrets are local development storage, **not encrypted storage or a production
secret vault**. They are outside the course files. Never distribute their `secrets.json`
file or include a real key in a support screenshot. If you have existing
`Foundry__Endpoint`, `Foundry__DeploymentName`, `Foundry__Credential`, or
`Foundry__ApiKey` environment variables, remove or update them deliberately: they
override user secrets. Restart the application after configuration changes.

If you reopened PowerShell, reconstruct the nonsecret settings using the suffix printed
by the provisioning script before running the configuration block:

```powershell
$suffix = "<your-six-character-suffix>"
$azure = [pscustomobject]@{
    SubscriptionId = "<subscription-id>"
    ResourceGroupName = "rg-northglass-$suffix"
    FoundryAccountName = "ai-northglass-$suffix"
    Location = "eastus2" # Use the region you selected.
    Endpoint = "https://ai-northglass-$suffix.services.ai.azure.com"
    DeploymentName = "chat-northglass-$suffix"
}
```

The deployment name is `chat-northglass-<suffix>`, **not** the underlying model name.
The application adds `/openai/v1/` to the resource endpoint. Don't supply a
project-scoped URL.

## Check the setup

Confirm the deployment without displaying keys:

```powershell
az cognitiveservices account deployment show `
    --name $azure.FoundryAccountName `
    --resource-group $azure.ResourceGroupName `
    --deployment-name $azure.DeploymentName `
    --subscription $azure.SubscriptionId `
    --query "{State:properties.provisioningState,Model:properties.model.name,Sku:sku.name}" `
    --output table
```

Expect state `Succeeded`, model `gpt-5-mini`, and SKU `GlobalStandard`. This confirms
provisioning, not a successful inference call. The first application model call is in
*Calling the model from the onboarding application*. Complete that module's code before submitting a document(
)for analysis.

If provisioning fails, the script stops with the Azure error and names the group that
may contain partial resources. It doesn't silently select another model or region.
Check your permissions, regional model availability, and quota. A `429` during model
use can mean the allocation is too small; wait and retry deliberately or adjust
capacity within your subscription's quota. The course sample is not a load test.

Azure can also reject deployment creation even when the catalog lists the model and
quota is available. If you receive error `715-123420` about unusual account activity,
stop and contact Azure support with the error details. Don't repeatedly create new
resources or switch accounts to get around that restriction. Clean up the partial
course group using the instructions below. This restriction blocked the final
`gpt-5-mini` provisioning validation; no automatic retry or alternative model was used.

## Delete the course resources

When you no longer need the environment, first stop the local application. This command
deletes **everything in this dedicated course group**, including anything you added
later. Check the names and subscription before running it:

```powershell
$azure | Format-List
az group delete --name $azure.ResourceGroupName --subscription $azure.SubscriptionId --yes
if ($LASTEXITCODE -ne 0) { throw "Resource group deletion failed." }
az group exists --name $azure.ResourceGroupName --subscription $azure.SubscriptionId --output tsv
```

Expect `false`. Foundry accounts can remain soft-deleted after group deletion. If you
want to remove that retained account permanently, purge **only this course account**:

```powershell
az cognitiveservices account purge `
    --name $azure.FoundryAccountName `
    --resource-group $azure.ResourceGroupName `
    --location $azure.Location `
    --subscription $azure.SubscriptionId
if ($LASTEXITCODE -ne 0) { throw "Account purge failed. Inspect the soft-deleted course account." }
```

Remove the four `Foundry` entries from the `northglass-onboarding` user-secrets store
if you no longer need them. Don't clear the entire store if it contains other settings.

## References

- [Foundry resource deployment](https://learn.microsoft.com/azure/foundry/how-to/create-resource-template)
- [Azure CLI account commands](https://learn.microsoft.com/cli/azure/cognitiveservices/account)
- [Azure CLI model deployment commands](https://learn.microsoft.com/cli/azure/cognitiveservices/account/deployment)
- [OpenAI-compatible v1 endpoint](https://learn.microsoft.com/azure/foundry/openai/api-version-lifecycle)
- [.NET user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets)
