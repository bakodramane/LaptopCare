param(
    [Parameter(Mandatory = $true)][string]$ExecutablePath,
    [Parameter(Mandatory = $true)][string]$ToolDll,
    [Parameter(Mandatory = $true)][string]$OutputJson,
    [Parameter(Mandatory = $true)][string]$OutputSummary,
    [Parameter(Mandatory = $true)][string]$WorkerOutput,
    [Parameter(Mandatory = $true)][string]$ExpectedAccountSid,
    [Parameter(Mandatory = $true)][int]$Samples,
    [Parameter(Mandatory = $true)][int]$SettleMilliseconds,
    [Parameter(Mandatory = $true)][int]$IdleMilliseconds,
    [Parameter(Mandatory = $true)][int]$StartupTimeoutMilliseconds,
    [Parameter(Mandatory = $true)][int]$CloseTimeoutMilliseconds
)

# This script is copied to a shared test directory and started as the temporary
# standard local account. It proves the child identity and privilege context,
# isolates the profile environment and runs the measurement tool.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$exitCode = 1

if (-not ('LaptopCareMeasurementWorkerTokenElevation' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LaptopCareMeasurementWorkerTokenElevation
{
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, out int tokenInformation, int tokenInformationLength, out int returnLength);

    public static bool IsElevated(IntPtr tokenHandle)
    {
        int elevated;
        int length;
        if (!GetTokenInformation(tokenHandle, 20, out elevated, sizeof(int), out length))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        return elevated != 0;
    }
}
'@
}

try {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [System.Security.Principal.WindowsPrincipal]::new($identity)
    $actualSid = $identity.User.Value
    if (-not [string]::Equals($actualSid, $ExpectedAccountSid, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'The measurement child identity does not match the expected temporary standard-account SID.'
    }
    $adminGroupSid = 'S-1-5-32-544'
    if ($principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'The measurement child process has the Administrator role in its token.'
    }
    if (@($identity.Groups | Where-Object { $_.Value -eq $adminGroupSid }).Count -gt 0) {
        throw 'The measurement child token contains the Administrators group SID.'
    }
    if ([LaptopCareMeasurementWorkerTokenElevation]::IsElevated($identity.Token)) {
        throw 'The measurement child process token is elevated.'
    }

    $separatorIndex = $identity.Name.IndexOf('\')
    if ($separatorIndex -lt 1) {
        throw 'The measurement child identity is not in machine\\user form.'
    }
    $accountName = $identity.Name.Substring($separatorIndex + 1)
    $machineName = $identity.Name.Substring(0, $separatorIndex)
    $profileDirectory = [Environment]::GetFolderPath('UserProfile')
    if ([string]::IsNullOrWhiteSpace($profileDirectory)) {
        throw 'The loaded measurement profile directory could not be resolved.'
    }
    if ($profileDirectory -notmatch ('\\' + [regex]::Escape($accountName) + '$')) {
        throw 'The loaded measurement profile directory does not belong to the temporary standard account.'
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

    $interactive = [Environment]::UserInteractive.ToString().ToLowerInvariant()
    & dotnet $ToolDll run `
        --executable $ExecutablePath `
        --output-json $OutputJson `
        --output-summary $OutputSummary `
        --samples $Samples `
        --settle-ms $SettleMilliseconds `
        --idle-ms $IdleMilliseconds `
        --startup-timeout-ms $StartupTimeoutMilliseconds `
        --close-timeout-ms $CloseTimeoutMilliseconds `
        --privilege-context 'temporary-standard-local-account' `
        --administrator-role 'false' `
        --token-elevated 'false' `
        --interactive $interactive *> $WorkerOutput
    $toolExitCode = $LASTEXITCODE
    if ($null -eq $toolExitCode) {
        throw 'The measurement tool did not return an exit code.'
    }
    $exitCode = $toolExitCode
}
catch {
    Add-Type -AssemblyName System.Core -ErrorAction SilentlyContinue
    Add-Content -LiteralPath $WorkerOutput -Value ("MEASUREMENT_WORKER_ERROR: " + $_.Exception.GetType().Name) -Encoding utf8
    $exitCode = 1
}

exit $exitCode
