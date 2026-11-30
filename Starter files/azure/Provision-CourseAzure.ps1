#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$')]
    [string]$SubscriptionId,

    [ValidatePattern('^[a-z0-9]+$')]
    [string]$Location = 'eastus2',

    [ValidateScript({
        if ($_ -cnotmatch '^[a-z0-9]{6}$') {
            throw 'Suffix must contain exactly six lowercase letters or digits.'
        }
        $true
    })]
    [string]$Suffix = ([guid]::NewGuid().ToString('N').Substring(0, 6)),

    [ValidateRange(1, 1000)]
    [int]$Capacity = 10
)

$ErrorActionPreference = 'Stop'
if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Install Azure CLI and run az login before running this script.'
}

function Invoke-AzureCli {
    param([Parameter(Mandatory = $true)][string[]]$CliArguments)

    $WhatIfPreference = $false
    $errorFile = [IO.Path]::GetTempFileName()
    try {
        # Windows PowerShell otherwise treats native stderr as a terminating error.
        $ErrorActionPreference = 'Continue'
        $output = & az @CliArguments --subscription $SubscriptionId `
            --only-show-errors --output json 2> $errorFile
        $exitCode = $LASTEXITCODE
        $details = Get-Content -LiteralPath $errorFile -Raw -ErrorAction Stop
        if ($exitCode -ne 0) {
            throw "Azure CLI failed ($exitCode): az $($CliArguments -join ' '). $details"
        }
        if (-not [string]::IsNullOrWhiteSpace($details)) {
            Write-Warning $details.Trim()
        }
        if ([string]::IsNullOrWhiteSpace(($output -join "`n"))) {
            throw "Azure CLI returned no JSON for: az $($CliArguments -join ' ')."
        }
        ($output -join "`n") | ConvertFrom-Json -ErrorAction Stop
    }
    finally {
        Remove-Item -LiteralPath $errorFile -ErrorAction Stop
    }
}

function Wait-AzureProvisioning {
    param([Parameter(Mandatory = $true)][string[]]$ShowArguments)

    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    do {
        $resource = Invoke-AzureCli -CliArguments $ShowArguments
        $state = [string]$resource.properties.provisioningState
        if ($state -eq 'Succeeded') {
            return $resource
        }
        if ([string]::IsNullOrWhiteSpace($state) -or $state -in @('Failed', 'Canceled')) {
            throw "Provisioning did not succeed (state '$state'): az $($ShowArguments -join ' ')."
        }
        Start-Sleep -Seconds 5
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timed out waiting for: az $($ShowArguments -join ' ')."
}

$resourceGroupName = "rg-northglass-$Suffix"
$accountName = "ai-northglass-$Suffix"
$deploymentName = "chat-northglass-$Suffix"

$subscription = Invoke-AzureCli -CliArguments @('account', 'show')
if ($subscription.id -ne $SubscriptionId -or $subscription.state -ne 'Enabled') {
    throw 'The requested subscription is not enabled or could not be verified.'
}
if ($subscription.environmentName -ne 'AzureCloud') {
    throw 'This course setup targets public Azure (AzureCloud), not a sovereign cloud.'
}
$provider = Invoke-AzureCli -CliArguments @(
    'provider', 'show', '--namespace', 'Microsoft.CognitiveServices'
)
if ($provider.registrationState -ne 'Registered') {
    throw (
        'Microsoft.CognitiveServices must already be registered. Ask your subscription administrator; ' +
        'this script does not register providers.'
    )
}
if (Invoke-AzureCli -CliArguments @('group', 'exists', '--name', $resourceGroupName)) {
    throw (
        "Resource group '$resourceGroupName' already exists. Nothing was changed. " +
        'Use a new suffix; this script never reuses an existing group.'
    )
}

Write-Host "Subscription: $($subscription.name) ($SubscriptionId)"
Write-Host "Region: $Location; model: gpt-5-mini (2025-08-07); SKU: GlobalStandard; capacity: $Capacity"
Write-Host "New resources: $resourceGroupName, $accountName, $deploymentName"
if (-not $PSCmdlet.ShouldProcess(
    "$($subscription.name) / $resourceGroupName",
    'Create the resource group, Foundry resource, and model deployment'
)) {
    return
}

try {
    $null = Invoke-AzureCli -CliArguments @(
        'group', 'create', '--name', $resourceGroupName, '--location', $Location,
        '--tags', 'course=northglass-onboarding', "suffix=$Suffix"
    )
    Write-Host 'Creating the Foundry resource...'
    $null = Invoke-AzureCli -CliArguments @(
        'cognitiveservices', 'account', 'create', '--name', $accountName,
        '--resource-group', $resourceGroupName, '--location', $Location,
        '--kind', 'AIServices', '--sku', 'S0', '--custom-domain', $accountName,
        '--tags', 'course=northglass-onboarding', "suffix=$Suffix", '--yes'
    )
    $account = Wait-AzureProvisioning -ShowArguments @(
        'cognitiveservices', 'account', 'show', '--name', $accountName,
        '--resource-group', $resourceGroupName
    )
    if ($account.properties.disableLocalAuth -eq $true -or
        $account.properties.publicNetworkAccess -eq 'Disabled') {
        throw (
            'Azure policy has disabled API-key authentication or public access. This setup cannot ' +
            'support the documented local-development path.'
        )
    }
    Write-Host 'Creating the model deployment...'
    $null = Invoke-AzureCli -CliArguments @(
        'cognitiveservices', 'account', 'deployment', 'create', '--name', $accountName,
        '--resource-group', $resourceGroupName, '--deployment-name', $deploymentName,
        '--model-format', 'OpenAI', '--model-name', 'gpt-5-mini',
        '--model-version', '2025-08-07', '--sku-name', 'GlobalStandard',
        '--sku-capacity', [string]$Capacity
    )
    $deployment = Wait-AzureProvisioning -ShowArguments @(
        'cognitiveservices', 'account', 'deployment', 'show', '--name', $accountName,
        '--resource-group', $resourceGroupName, '--deployment-name', $deploymentName
    )
    if ($deployment.sku.name -ne 'GlobalStandard' -or
        $deployment.properties.model.name -ne 'gpt-5-mini' -or
        $deployment.properties.model.version -ne '2025-08-07') {
        throw 'The deployed model or billing SKU does not match the requested course configuration.'
    }
}
catch {
    Write-Warning (
        "Setup did not complete. Inspect only '$resourceGroupName' in subscription " +
        "'$SubscriptionId' for partial resources. The README explains how to delete that group " +
        'before trying again.'
    )
    throw
}

Write-Host (
    'Azure setup completed. No keys were displayed or written to disk. ' +
    'Configure user secrets using azure\README.md.'
)
[pscustomobject]@{
    SubscriptionId = $SubscriptionId
    ResourceGroupName = $resourceGroupName
    FoundryAccountName = $accountName
    Location = $Location
    Suffix = $Suffix
    Endpoint = "https://$accountName.services.ai.azure.com"
    DeploymentName = $deploymentName
}
