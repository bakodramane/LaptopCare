param(
    [Parameter(Mandatory = $true)][string]$TestScript,
    [Parameter(Mandatory = $true)][string]$InstallerPath,
    [Parameter(Mandatory = $true)][string]$PackageToolDll,
    [Parameter(Mandatory = $true)][string]$AppVersion,
    [Parameter(Mandatory = $true)][string]$ReportPath,
    [Parameter(Mandatory = $true)][string]$TempRoot,
    [Parameter(Mandatory = $true)][string]$ExpectedAccountSid,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [Parameter(Mandatory = $true)][string]$RecoverySmokeScript,
    [Parameter(Mandatory = $true)][string]$RecoveryExecutable,
    [switch]$SmokeLaunch
)

# This script is copied to a shared test directory and started as the temporary
# standard local account. It writes the only output to OutputPath so the
# privileged caller can remove the test account name before showing or uploading it.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$exitCode = 1

try {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $actualSid = $identity.User.Value
    if (-not [string]::Equals($actualSid, $ExpectedAccountSid, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Child process identity does not match the expected temporary standard-account SID.'
    }
    $separatorIndex = $identity.Name.IndexOf('\')
    if ($separatorIndex -lt 1) {
        throw 'Child process identity name is not in machine\\user form.'
    }
    $accountName = $identity.Name.Substring($separatorIndex + 1)
    $machineName = $identity.Name.Substring(0, $separatorIndex)

    # Start-Process inherits some profile variables from the privileged caller.
    # Replace them with the loaded profile paths of the actual standard account.
    $profileDirectory = [Environment]::GetFolderPath('UserProfile')
    if ([string]::IsNullOrWhiteSpace($profileDirectory)) {
        throw 'The loaded standard-account profile directory could not be resolved.'
    }
    if ($profileDirectory -notmatch ('\\' + [regex]::Escape($accountName) + '$')) {
        throw 'The loaded profile directory does not belong to the standard test account.'
    }
    $localApplicationData = Join-Path $profileDirectory 'AppData\Local'
    $roamingApplicationData = Join-Path $profileDirectory 'AppData\Roaming'
    New-Item -ItemType Directory -Force -Path $localApplicationData | Out-Null
    New-Item -ItemType Directory -Force -Path $roamingApplicationData | Out-Null
    $env:USERPROFILE = $profileDirectory
    $env:LOCALAPPDATA = $localApplicationData
    $env:APPDATA = $roamingApplicationData
    $env:USERNAME = $accountName
    $env:USERDOMAIN = $machineName
    $profileRoot = [System.IO.Path]::GetPathRoot($profileDirectory).TrimEnd([char]'\')
    $env:HOMEDRIVE = $profileRoot
    $env:HOMEPATH = $profileDirectory.Substring($profileRoot.Length)
    $tempDirectory = Join-Path $localApplicationData 'Temp'
    New-Item -ItemType Directory -Force -Path $tempDirectory | Out-Null
    $env:TEMP = $tempDirectory
    $env:TMP = $tempDirectory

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

    if (-not (Test-Path -LiteralPath $RecoverySmokeScript -PathType Leaf)) {
        throw 'The packaged recovery smoke script was not found.'
    }
    if (-not (Test-Path -LiteralPath $RecoveryExecutable -PathType Leaf)) {
        throw 'The packaged recovery smoke executable was not found.'
    }
    $recoveryDataDirectory = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'LaptopCare'
    $recoveryReport = Join-Path (Split-Path -Parent $OutputPath) 'packaged-recovery-report.txt'
    try {
        & $RecoverySmokeScript `
            -ExecutablePath $RecoveryExecutable `
            -DataDirectory $recoveryDataDirectory `
            -ReportPath $recoveryReport
    }
    catch {
        Add-Content -LiteralPath $OutputPath -Value ("PACKAGED_RECOVERY_SMOKE_ERROR: " + $_.Exception.Message) -Encoding utf8
        throw 'Packaged recovery smoke failed.'
    }
    finally {
        if (Test-Path -LiteralPath $recoveryReport -PathType Leaf) {
            foreach ($line in (Get-Content -LiteralPath $recoveryReport)) {
                Add-Content -LiteralPath $OutputPath -Value $line -Encoding utf8
            }
        }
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
