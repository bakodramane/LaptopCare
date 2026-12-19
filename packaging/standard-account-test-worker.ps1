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
    $exitCode = 1
}

exit $exitCode
