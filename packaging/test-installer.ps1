param(
    [string]$InstallerPath = "",
    [string]$PackageToolProject = "",
    [string]$PackageToolDll = "",
    [string]$AppVersion = "",
    [string]$ReportPath = "",
    [string]$TempRoot = "",
    [ValidateSet('AdministratorRunner', 'StandardAccount')]
    [string]$AccountMode = 'AdministratorRunner',
    [string]$ExpectedAccountSid = "",
    [switch]$SmokeLaunch
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $InstallerPath) {
    $InstallerPath = Join-Path $repoRoot 'artifacts\LaptopCare-win-x64-setup.exe'
}
if (-not $PackageToolDll -and -not $PackageToolProject) {
    $PackageToolProject = Join-Path $repoRoot 'tools\LaptopCare.PackageTool\LaptopCare.PackageTool.csproj'
}
if (-not $ReportPath) {
    $ReportPath = Join-Path $repoRoot 'artifacts\installer-validation.txt'
}
if (-not $AppVersion) {
    $manifestPath = Join-Path $repoRoot 'artifacts\portable-package\package-manifest.json'
    $manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
    $AppVersion = $manifest.version
}
$InstallerPath = (Resolve-Path -LiteralPath $InstallerPath).Path
if (-not $PackageToolDll) {
    $PackageToolProject = (Resolve-Path -LiteralPath $PackageToolProject).Path
}
else {
    $PackageToolDll = (Resolve-Path -LiteralPath $PackageToolDll).Path
}
$reportDirectory = Split-Path -Parent $ReportPath
if ($reportDirectory) {
    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
}

$reportLines = [System.Collections.Generic.List[string]]::new()
function Write-Report {
    param([string]$Message)
    Write-Host $Message
    $script:reportLines.Add($Message)
}

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        throw $Message
    }
}

function Test-TokenElevated {
    param([System.Security.Principal.WindowsIdentity]$Identity)
    if (-not ('LaptopCareTokenElevation' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LaptopCareTokenElevation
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
    return [LaptopCareTokenElevation]::IsElevated($Identity.Token)
}

function Invoke-Exe {
    param(
        [string]$FilePath,
        [string[]]$Arguments,
        [switch]$NoWait
    )
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $FilePath
    $startInfo.UseShellExecute = $false
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }
    $process = [System.Diagnostics.Process]::Start($startInfo)
    if (-not $NoWait) {
        $process.WaitForExit()
    }
    return $process
}

function Invoke-PackageTool {
    param([string[]]$Arguments)
    if ($PackageToolDll) {
        & dotnet $PackageToolDll @Arguments
    }
    else {
        & dotnet run --project $PackageToolProject --configuration Release --no-build -- @Arguments
    }
    if ($LASTEXITCODE -ne 0) {
        throw "PackageTool failed with exit code ${LASTEXITCODE}: $($Arguments -join ' ')"
    }
}

function Wait-Removed {
    param(
        [string[]]$Paths,
        [int]$TimeoutSeconds,
        [string]$Description
    )
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $remaining = @($Paths | Where-Object { Test-Path -LiteralPath $_ })
        if ($remaining.Count -eq 0) {
            return
        }
        Start-Sleep -Milliseconds 250
    }
    $stillPresent = @($Paths | Where-Object { Test-Path -LiteralPath $_ }) -join ', '
    throw "Timed out waiting for removal of $Description. Still present: $stillPresent"
}

function Wait-MutexExists {
    param(
        [string]$Name,
        [int]$TimeoutSeconds
    )
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $mutex = [System.Threading.Mutex]::OpenExisting($Name)
            $mutex.Dispose()
            return
        }
        catch [System.Threading.WaitHandleCannotBeOpenedException] {
        }
        catch [System.UnauthorizedAccessException] {
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Timed out waiting for mutex '$Name'."
}

function Get-MutexHolderProcess {
    $holderScript = "`$mutex = [System.Threading.Mutex]::new(`$false, 'LaptopCare.AppMutex'); Start-Sleep -Seconds 300"
    $pwshPath = (Get-Process -Id $PID).Path
    return Invoke-Exe -FilePath $pwshPath -Arguments @('-NoProfile', '-Command', $holderScript) -NoWait
}

function Stop-MutexHolder {
    param([System.Diagnostics.Process]$Process)
    if ($null -ne $Process -and -not $Process.HasExited) {
        $Process.Kill()
        $Process.WaitForExit()
    }
}

function Invoke-Setup {
    param(
        [string]$Directory,
        [string]$LogPath
    )
    $arguments = [System.Collections.Generic.List[string]]::new()
    foreach ($argument in @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/NOCLOSEAPPLICATIONS')) {
        $arguments.Add($argument)
    }
    if ($Directory) {
        $arguments.Add("/DIR=$Directory")
    }
    if ($LogPath) {
        $arguments.Add("/LOG=$LogPath")
    }
    $process = Invoke-Exe -FilePath $InstallerPath -Arguments $arguments.ToArray()
    return $process.ExitCode
}

function Invoke-Uninstall {
    param(
        [string]$InstallDirectory,
        [string]$LogPath
    )
    $uninstaller = Join-Path $InstallDirectory 'unins000.exe'
    Assert-True (Test-Path -LiteralPath $uninstaller) "Uninstaller was not found: $uninstaller"
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    if ($LogPath) {
        $arguments += "/LOG=$LogPath"
    }
    $process = Invoke-Exe -FilePath $uninstaller -Arguments $arguments
    return $process.ExitCode
}

function Assert-NoAppProcess {
    $appProcesses = @(Get-Process -Name 'LaptopCare' -ErrorAction SilentlyContinue)
    Assert-True ($appProcesses.Count -eq 0) "Installer or uninstaller launched LaptopCare automatically."
}

function Invoke-SmokeLaunch {
    param([string]$InstallDirectory)
    $executable = Join-Path $InstallDirectory 'LaptopCare.exe'
    Assert-True (Test-Path -LiteralPath $executable) "Smoke launch executable was not found: $executable"
    $process = Invoke-Exe -FilePath $executable -Arguments @() -NoWait
    try {
        $deadline = (Get-Date).AddSeconds(30)
        $mutexSeen = $false
        $windowSeen = $false
        while ((Get-Date) -lt $deadline) {
            if ($process.HasExited) {
                break
            }
            if (-not $mutexSeen) {
                try {
                    $mutex = [System.Threading.Mutex]::OpenExisting('LaptopCare.AppMutex')
                    $mutex.Dispose()
                    $mutexSeen = $true
                }
                catch [System.Threading.WaitHandleCannotBeOpenedException] {
                }
                catch [System.UnauthorizedAccessException] {
                }
            }
            $process.Refresh()
            if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
                $windowSeen = $true
            }
            if ($mutexSeen -and $windowSeen) {
                break
            }
            Start-Sleep -Milliseconds 200
        }
        Assert-True (-not $process.HasExited) "Smoke launch process exited before startup checks completed (exit code $($process.ExitCode))."
        Assert-True $mutexSeen "Smoke launch did not create the expected LaptopCare.AppMutex."
        Assert-True $windowSeen "Smoke launch did not create a main window."
        $closeRequested = $process.CloseMainWindow()
        Assert-True $closeRequested "Smoke launch could not send a graceful close request to the main window."
        $exited = $process.WaitForExit(30000)
        Assert-True $exited "Smoke launch did not exit within 30 seconds after the close request."
        Assert-True ($process.ExitCode -eq 0) "Smoke launch exited with code $($process.ExitCode)."
        Write-Report 'Smoke launch: installed LaptopCare.exe started, created its session mutex and main window, accepted a graceful close request and exited with code 0. This is a startup/exit smoke check, not full GUI verification.'
    }
    finally {
        if (-not $process.HasExited) {
            $process.Kill()
            $process.WaitForExit()
        }
        $process.Dispose()
    }
}

function Assert-Shortcut {
    param([string]$InstallDirectory)
    Assert-True (Test-Path -LiteralPath $shortcutPath) "Start-menu shortcut was not created: $shortcutPath"
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $expectedTarget = [System.IO.Path]::GetFullPath((Join-Path $InstallDirectory 'LaptopCare.exe'))
    $actualTarget = [System.IO.Path]::GetFullPath($shortcut.TargetPath)
    Assert-True ([string]::Equals($actualTarget, $expectedTarget, [System.StringComparison]::OrdinalIgnoreCase)) `
        "Start-menu shortcut target '$actualTarget' does not match '$expectedTarget'."
    $expectedWorkingDirectory = $InstallDirectory.TrimEnd([char]'\')
    $actualWorkingDirectory = $shortcut.WorkingDirectory.TrimEnd([char]'\')
    Assert-True ([string]::Equals($actualWorkingDirectory, $expectedWorkingDirectory, [System.StringComparison]::OrdinalIgnoreCase)) `
        "Start-menu shortcut working directory '$actualWorkingDirectory' does not match '$expectedWorkingDirectory'."
}

function Assert-UninstallEntry {
    param([string]$InstallDirectory)
    Assert-True (Test-Path -LiteralPath $uninstallKey) "Per-user uninstall entry was not created: $uninstallKey"
    $entry = Get-ItemProperty -LiteralPath $uninstallKey
    Assert-True ($entry.DisplayName -eq 'LaptopCare') "Uninstall entry DisplayName is '$($entry.DisplayName)'."
    Assert-True ($entry.DisplayVersion -eq $AppVersion) "Uninstall entry DisplayVersion is '$($entry.DisplayVersion)', expected '$AppVersion'."
    Assert-True (-not [string]::IsNullOrWhiteSpace($entry.UninstallString)) "Uninstall entry has no UninstallString."
    Assert-True ($entry.UninstallString -match 'unins000\.exe') "Uninstall entry UninstallString does not name unins000.exe."
    Assert-True (-not [string]::IsNullOrWhiteSpace($entry.InstallLocation)) "Uninstall entry has no InstallLocation."
    Assert-True ([string]::Equals($entry.InstallLocation.TrimEnd([char]'\'), $InstallDirectory.TrimEnd([char]'\'), [System.StringComparison]::OrdinalIgnoreCase)) `
        "Uninstall entry InstallLocation '$($entry.InstallLocation)' does not match '$InstallDirectory'."

    foreach ($machineKey in $machineUninstallKeys) {
        Assert-True (-not (Test-Path -LiteralPath $machineKey)) "Unexpected non-current-user uninstall entry was created: $machineKey"
    }
    foreach ($runKey in @('HKCU:\Software\Microsoft\Windows\CurrentVersion\Run', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run')) {
        if (Test-Path -LiteralPath $runKey) {
            $valueNames = @((Get-Item -LiteralPath $runKey).GetValueNames())
            Assert-True (-not ($valueNames -match 'LaptopCare')) "Unexpected startup entry found under $runKey."
        }
    }
}

function Assert-SyntheticDataPreserved {
    Assert-True (Test-Path -LiteralPath $settingsPath) "Synthetic settings.json was removed."
    Assert-True ([System.IO.File]::ReadAllText($settingsPath) -ceq $settingsContent) "Synthetic settings.json content changed."
    Assert-True (Test-Path -LiteralPath $activityPath) "Synthetic activity.json was removed."
    Assert-True ([System.IO.File]::ReadAllText($activityPath) -ceq $activityContent) "Synthetic activity.json content changed."
    Assert-True (Test-Path -LiteralPath $exportedReportPath) "Synthetic exported report was removed."
    Assert-True ([System.IO.File]::ReadAllText($exportedReportPath) -ceq $exportedReportContent) "Synthetic exported report content changed."
}

# Inno Setup AppId is defined in packaging/installer.iss. The uninstall key uses
# the literal AppId including braces, followed by _is1.
$appId = '{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}'
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\${appId}_is1"
$machineUninstallKeys = @(
    "HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\${appId}_is1",
    "HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\${appId}_is1",
    "HKCU:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\${appId}_is1"
)
$programsDirectory = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$shortcutPath = Join-Path $programsDirectory 'LaptopCare.lnk'
$defaultInstallDirectory = Join-Path $env:LOCALAPPDATA 'Programs\LaptopCare'
$dataDirectory = Join-Path $env:LOCALAPPDATA 'LaptopCare'
$settingsPath = Join-Path $dataDirectory 'settings.json'
$activityPath = Join-Path $dataDirectory 'activity.json'
$settingsContent = '{"schemaVersion":1,"language":"en","activityRetentionDays":30,"installerTestMarker":"SYNTHETIC-INSTALLER-TEST"}'
$activityContent = '{"schemaVersion":1,"entries":[],"installerTestMarker":"SYNTHETIC-INSTALLER-TEST"}'

$tempBase = if ($TempRoot) { $TempRoot } else { $env:RUNNER_TEMP }
if (-not (Test-Path -LiteralPath $tempBase)) {
    New-Item -ItemType Directory -Force -Path $tempBase | Out-Null
}
$testRoot = Join-Path $tempBase ('LaptopCare installer test ' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$customInstallDirectory = Join-Path $testRoot 'Laptop Care Tëst Ünïcode'
$exportedReportDirectory = Join-Path $testRoot 'Exported Report Tëst'
$exportedReportPath = Join-Path $exportedReportDirectory 'LaptopCare Report Tëst.txt'
$exportedReportContent = 'SYNTHETIC EXPORTED REPORT - must be preserved by uninstall.'
$createdDataDirectory = $false
$mutexHolder = $null

try {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [System.Security.Principal.WindowsPrincipal]::new($identity)
    $isAdministrator = $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
    $isElevated = Test-TokenElevated -Identity $identity
    $adminGroupSid = 'S-1-5-32-544'
    $hasAdminGroupInToken = (@($identity.Groups | Where-Object { $_.Value -eq $adminGroupSid }).Count -gt 0)
    $interactive = [Environment]::UserInteractive

    if ($AccountMode -eq 'StandardAccount') {
        Assert-True (-not [string]::IsNullOrWhiteSpace($ExpectedAccountSid)) "Standard-account validation requires the expected test-account SID."
        $actualSid = $identity.User.Value
        $sidMatches = [string]::Equals($actualSid, $ExpectedAccountSid, [System.StringComparison]::OrdinalIgnoreCase)
        Assert-True $sidMatches "Child process identity does not match the expected temporary standard-account SID."
        Assert-True (-not $isAdministrator) "Standard-account validation child process has the Administrator role in its token."
        Assert-True (-not $hasAdminGroupInToken) "Standard-account validation child token contains the Administrators group SID."
        Assert-True (-not $isElevated) "Standard-account validation child process token is elevated."
        $separatorIndex = $identity.Name.IndexOf('\')
        $identityUserName = $identity.Name.Substring($separatorIndex + 1)
        $expectedProfile = Join-Path $env:SystemDrive "Users\$identityUserName"
        $profileMatches = ($env:USERNAME -ieq $identityUserName) -and
            ($identity.Name -ieq "$env:COMPUTERNAME\$env:USERNAME") -and
            ($env:USERPROFILE -ieq $expectedProfile) -and
            ($env:LOCALAPPDATA -ieq (Join-Path $expectedProfile 'AppData\Local')) -and
            ($env:APPDATA -ieq (Join-Path $expectedProfile 'AppData\Roaming')) -and
            (Test-Path -LiteralPath $env:LOCALAPPDATA) -and
            (Test-Path -LiteralPath $env:APPDATA)
        Assert-True $profileMatches "Child process environment does not match the standard test account profile."
        Write-Report 'Validation account mode: StandardAccount'
        Write-Report 'Account type: temporary local standard user (name omitted)'
        Write-Report 'Identity SID matches expected test account: True'
        Write-Report 'Administrator role in current token: False'
        Write-Report "Administrators group SID present in token: $hasAdminGroupInToken"
        Write-Report 'Token elevated: False'
        Write-Report 'Profile environment matches actual test-account profile: True'
        Write-Report "Interactive session: $interactive"
        Write-Output "::notice title=Standard-account installer privilege context::Temporary local standard account; SID match: True; Administrator role in current token: False; Elevated: False; Interactive session: $interactive"
    }
    else {
        Write-Report 'Validation account mode: AdministratorRunner'
        Write-Report "CI account: $($identity.Name)"
        Write-Report "Administrator role in current token: $isAdministrator"
        Write-Report "Administrators group SID present in token: $hasAdminGroupInToken"
        Write-Report "Token elevated: $isElevated"
        Write-Report "Interactive session: $interactive"
        Write-Output "::notice title=Installer privilege context::CI account $($identity.Name); Administrator role in current token: $isAdministrator; Interactive session: $interactive"
    }
    Write-Report "Installer: $InstallerPath"
    Write-Report "Installer SHA-256: $((Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash.ToLowerInvariant())"
    Write-Report "App version: $AppVersion"

    Assert-True (-not (Test-Path -LiteralPath $defaultInstallDirectory)) "Default per-user install directory already exists: $defaultInstallDirectory"
    Assert-True (-not (Test-Path -LiteralPath $shortcutPath)) "Start-menu shortcut already exists: $shortcutPath"
    Assert-True (-not (Test-Path -LiteralPath $uninstallKey)) "Uninstall entry already exists: $uninstallKey"
    Assert-True (-not (Test-Path -LiteralPath $dataDirectory)) "Synthetic test requires no existing LaptopCare user data directory: $dataDirectory"

    New-Item -ItemType Directory -Path $testRoot | Out-Null
    New-Item -ItemType Directory -Path $dataDirectory | Out-Null
    $createdDataDirectory = $true
    [System.IO.File]::WriteAllText($settingsPath, $settingsContent, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($activityPath, $activityContent, [System.Text.UTF8Encoding]::new($false))
    New-Item -ItemType Directory -Path $exportedReportDirectory | Out-Null
    [System.IO.File]::WriteAllText($exportedReportPath, $exportedReportContent, [System.Text.UTF8Encoding]::new($false))

    Write-Report ''
    Write-Report 'Test 1: default per-user installation, payload verification and uninstall'
    $exitCode = Invoke-Setup -Directory '' -LogPath (Join-Path $testRoot 'default-install.log')
    Assert-True ($exitCode -eq 0) "Default installation failed with exit code $exitCode."
    Assert-True (Test-Path -LiteralPath (Join-Path $defaultInstallDirectory 'LaptopCare.exe')) "Default install did not place LaptopCare.exe under the per-user application directory."
    Assert-True (Test-Path -LiteralPath (Join-Path $defaultInstallDirectory 'unins000.exe')) "Default install did not place unins000.exe."
    Assert-True (Test-Path -LiteralPath (Join-Path $defaultInstallDirectory 'unins000.dat')) "Default install did not place unins000.dat."
    Assert-NoAppProcess
    Assert-Shortcut -InstallDirectory $defaultInstallDirectory
    Assert-UninstallEntry -InstallDirectory $defaultInstallDirectory
    Invoke-PackageTool @('verify-installed', '--install-dir', $defaultInstallDirectory)
    Assert-SyntheticDataPreserved
    Write-Report 'Default install: passed'

    if ($SmokeLaunch) {
        Write-Report ''
        Write-Report 'Explicit smoke launch of the installed executable under the validation account'
        Invoke-SmokeLaunch -InstallDirectory $defaultInstallDirectory
        Assert-NoAppProcess
        Assert-SyntheticDataPreserved
    }

    $exitCode = Invoke-Uninstall -InstallDirectory $defaultInstallDirectory -LogPath (Join-Path $testRoot 'default-uninstall.log')
    Assert-True ($exitCode -eq 0) "Default uninstall failed with exit code $exitCode."
    Wait-Removed -Paths @($defaultInstallDirectory, $shortcutPath, $uninstallKey) -TimeoutSeconds 60 -Description 'default install files, shortcut and uninstall entry'
    Assert-NoAppProcess
    Assert-SyntheticDataPreserved
    Write-Report 'Default uninstall and data preservation: passed'

    Write-Report ''
    Write-Report 'Test 2: custom path with spaces and non-ASCII characters, upgrade, running-app handling and uninstall'
    $exitCode = Invoke-Setup -Directory $customInstallDirectory -LogPath (Join-Path $testRoot 'custom-install.log')
    Assert-True ($exitCode -eq 0) "Custom-path installation failed with exit code $exitCode."
    Assert-True (Test-Path -LiteralPath (Join-Path $customInstallDirectory 'LaptopCare.exe')) "Custom-path install did not place LaptopCare.exe."
    Assert-NoAppProcess
    Assert-Shortcut -InstallDirectory $customInstallDirectory
    Assert-UninstallEntry -InstallDirectory $customInstallDirectory
    Invoke-PackageTool @('verify-installed', '--install-dir', $customInstallDirectory)
    Assert-SyntheticDataPreserved
    Write-Report 'Custom-path install: passed'

    $installedReadme = Join-Path $customInstallDirectory 'PORTABLE-README.txt'
    $installedExe = Join-Path $customInstallDirectory 'LaptopCare.exe'
    $tamperMarker = 'PRE-UPGRADE TAMPER MARKER'
    [System.IO.File]::AppendAllText($installedReadme, "`n$tamperMarker`n", [System.Text.UTF8Encoding]::new($false))
    Assert-True ([System.IO.File]::ReadAllText($installedReadme).Contains($tamperMarker)) "Could not prepare upgrade test file."
    $exeHashBefore = (Get-FileHash -LiteralPath $installedExe -Algorithm SHA256).Hash

    $mutexHolder = Get-MutexHolderProcess
    Wait-MutexExists -Name 'LaptopCare.AppMutex' -TimeoutSeconds 15
    $exitCode = Invoke-Setup -Directory '' -LogPath (Join-Path $testRoot 'blocked-install.log')
    Assert-True ($exitCode -ne 0) "Installation with the running-app mutex present returned success (exit code 0)."
    Assert-True (-not $mutexHolder.HasExited) "Installer terminated the process holding the running-app mutex."
    Assert-True ([System.IO.File]::ReadAllText($installedReadme).Contains($tamperMarker)) "Blocked installation changed an installed file."
    Assert-True ((Get-FileHash -LiteralPath $installedExe -Algorithm SHA256).Hash -eq $exeHashBefore) "Blocked installation changed LaptopCare.exe."
    Write-Report "Installation with running-app mutex refused with exit code $exitCode; installed files and mutex holder unchanged."
    Stop-MutexHolder -Process $mutexHolder
    $mutexHolder = $null

    $mutexHolder = Get-MutexHolderProcess
    Wait-MutexExists -Name 'LaptopCare.AppMutex' -TimeoutSeconds 15
    $exitCode = Invoke-Uninstall -InstallDirectory $customInstallDirectory -LogPath (Join-Path $testRoot 'blocked-uninstall.log')
    Assert-True ($exitCode -ne 0) "Uninstallation with the running-app mutex present returned success (exit code 0)."
    Assert-True (-not $mutexHolder.HasExited) "Uninstaller terminated the process holding the running-app mutex."
    Assert-True (Test-Path -LiteralPath $installedExe) "Blocked uninstallation removed LaptopCare.exe."
    Write-Report "Uninstallation with running-app mutex refused with exit code $exitCode; installed files and mutex holder unchanged."
    Stop-MutexHolder -Process $mutexHolder
    $mutexHolder = $null

    $exitCode = Invoke-Setup -Directory '' -LogPath (Join-Path $testRoot 'upgrade-install.log')
    Assert-True ($exitCode -eq 0) "Upgrade/reinstallation failed with exit code $exitCode."
    Assert-True (-not (Test-Path -LiteralPath $defaultInstallDirectory)) "Upgrade installed into the default directory instead of the previous installation directory."
    Assert-True (-not ([System.IO.File]::ReadAllText($installedReadme).Contains($tamperMarker))) "Upgrade did not replace the tampered installed file."
    Assert-True (Test-Path -LiteralPath $installedExe) "Upgrade removed LaptopCare.exe."
    Assert-NoAppProcess
    Assert-Shortcut -InstallDirectory $customInstallDirectory
    Assert-UninstallEntry -InstallDirectory $customInstallDirectory
    Invoke-PackageTool @('verify-installed', '--install-dir', $customInstallDirectory)
    Assert-SyntheticDataPreserved
    $shortcutCount = @(Get-ChildItem -LiteralPath $programsDirectory -Filter 'LaptopCare*.lnk' -ErrorAction SilentlyContinue).Count
    Assert-True ($shortcutCount -eq 1) "Expected one LaptopCare Start-menu shortcut after upgrade, found $shortcutCount."
    Write-Report 'Upgrade/reinstallation, previous directory, repair and single shortcut/uninstall entry: passed'

    $exitCode = Invoke-Uninstall -InstallDirectory $customInstallDirectory -LogPath (Join-Path $testRoot 'custom-uninstall.log')
    Assert-True ($exitCode -eq 0) "Custom-path uninstall failed with exit code $exitCode."
    Wait-Removed -Paths @($customInstallDirectory, $shortcutPath, $uninstallKey) -TimeoutSeconds 60 -Description 'custom install files, shortcut and uninstall entry'
    Assert-NoAppProcess
    Assert-SyntheticDataPreserved
    Write-Report 'Custom-path uninstall, file/shortcut/uninstall-entry removal and data preservation: passed'
    Write-Report ''
    Write-Report 'All installer checks passed.'
}
catch {
    $failureMessage = $_.Exception.Message
    Write-Host "Installer validation failed: $failureMessage"
    Write-Output "::error title=Installer validation failed::$failureMessage"
    $script:reportLines.Add("ERROR: $failureMessage")
    throw
}
finally {
    if ($null -ne $mutexHolder) {
        Stop-MutexHolder -Process $mutexHolder
    }
    if ($createdDataDirectory -and (Test-Path -LiteralPath $dataDirectory)) {
        Remove-Item -LiteralPath $dataDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $testRoot) {
        Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
    [System.IO.File]::WriteAllLines($ReportPath, $reportLines, [System.Text.UTF8Encoding]::new($false))
}
