param(
    [Parameter(Mandatory = $true)][string]$TestScript,
    [Parameter(Mandatory = $true)][string]$InstallerPath,
    [Parameter(Mandatory = $true)][string]$PackageToolDll,
    [Parameter(Mandatory = $true)][string]$AppVersion,
    [Parameter(Mandatory = $true)][string]$ReportPath,
    [Parameter(Mandatory = $true)][string]$TempRoot,
    [Parameter(Mandatory = $true)][string]$ExpectedAccountSid,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [switch]$SmokeLaunch
)

# This script is copied to a shared test directory and started as the temporary
# standard local account. It writes the only output to OutputPath so the
# privileged caller can remove the test account name before showing or uploading it.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$exitCode = 1

try {
    $missingEnvironment = @()
    foreach ($variableName in @('USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'USERNAME')) {
        if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($variableName))) {
            $missingEnvironment += $variableName
        }
    }
    if ($missingEnvironment.Count -gt 0) {
        throw "Required profile environment variables are empty: $($missingEnvironment -join ', ')."
    }

    $parameters = @{
        InstallerPath       = $InstallerPath
        PackageToolDll      = $PackageToolDll
        AppVersion          = $AppVersion
        ReportPath          = $ReportPath
        TempRoot            = $TempRoot
        AccountMode         = 'StandardAccount'
        ExpectedAccountSid  = $ExpectedAccountSid
    }
    if ($SmokeLaunch) {
        $parameters.SmokeLaunch = $true
    }

    & $TestScript @parameters *> $OutputPath
    if (-not $?) {
        throw 'Installer test script reported failure.'
    }
    $exitCode = 0
}
catch {
    $message = $_.Exception.Message
    Add-Content -LiteralPath $OutputPath -Value "ERROR: $message" -Encoding utf8
    if ($_.InvocationInfo) {
        $position = ($_.InvocationInfo.PositionMessage -replace "`r?`n", ' ')
        Add-Content -LiteralPath $OutputPath -Value "POSITION: $position" -Encoding utf8
    }
    $exitCode = 1
}

exit $exitCode
