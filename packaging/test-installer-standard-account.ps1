param(
    [string]$InstallerPath = "",
    [string]$PackageToolProject = "",
    [string]$AppVersion = "",
    [string]$ReportPath = "",
    [string]$PackageDirectory = "",
    [switch]$SkipSmokeLaunch
)

# This validation creates a temporary local standard user account on a
# disposable GitHub-hosted Windows runner, runs packaging/test-installer.ps1
# under that account, and removes the account and its profile afterwards.
# It must never run on a developer or shared machine.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if ([System.Environment]::OSVersion.Platform -ne [System.PlatformID]::Win32NT) {
    throw 'Standard-account installer validation requires Windows.'
}
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Standard-account installer validation creates a temporary local Windows account and is allowed only on a disposable GitHub-hosted runner (GITHUB_ACTIONS=true, RUNNER_ENVIRONMENT=github-hosted).'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $InstallerPath) {
    $InstallerPath = Join-Path $repoRoot 'artifacts\LaptopCare-win-x64-setup.exe'
}
if (-not $PackageToolProject) {
    $PackageToolProject = Join-Path $repoRoot 'tools\LaptopCare.PackageTool\LaptopCare.PackageTool.csproj'
}
if (-not $ReportPath) {
    $ReportPath = Join-Path $repoRoot 'artifacts\installer-standard-account-validation.txt'
}
if (-not $AppVersion) {
    $manifestPath = Join-Path $repoRoot 'artifacts\portable-package\package-manifest.json'
    $manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
    $AppVersion = $manifest.version
}
if (-not $PackageDirectory) {
    $PackageDirectory = Join-Path $repoRoot 'artifacts\portable-package'
}
if (-not (Test-Path -LiteralPath $PackageDirectory -PathType Container)) {
    throw 'The verified staged package directory was not found.'
}
if (-not (Test-Path -LiteralPath (Join-Path $PackageDirectory 'LaptopCare.exe') -PathType Leaf)) {
    throw 'The verified staged package does not contain LaptopCare.exe.'
}
$PackageDirectory = (Resolve-Path -LiteralPath $PackageDirectory).Path
$InstallerPath = (Resolve-Path -LiteralPath $InstallerPath).Path
$PackageToolProject = (Resolve-Path -LiteralPath $PackageToolProject).Path
$PackageToolOutput = Join-Path (Split-Path -Parent $PackageToolProject) 'bin\Release\net10.0'
$PackageToolDllPath = Join-Path $PackageToolOutput 'LaptopCare.PackageTool.dll'
if (-not (Test-Path -LiteralPath $PackageToolDllPath)) {
    throw "Built PackageTool was not found: $PackageToolDllPath"
}
$TestScriptPath = Join-Path $PSScriptRoot 'test-installer.ps1'
$WorkerScriptPath = Join-Path $PSScriptRoot 'standard-account-test-worker.ps1'
$RecoverySmokeScriptPath = Join-Path $PSScriptRoot 'packaged-recovery-smoke.ps1'
if (-not (Test-Path -LiteralPath $TestScriptPath)) {
    throw "Installer test script was not found: $TestScriptPath"
}
if (-not (Test-Path -LiteralPath $WorkerScriptPath)) {
    throw "Standard-account worker script was not found: $WorkerScriptPath"
}
if (-not (Test-Path -LiteralPath $RecoverySmokeScriptPath)) {
    throw "Packaged recovery smoke script was not found: $RecoverySmokeScriptPath"
}
$reportDirectory = Split-Path -Parent $ReportPath
if ($reportDirectory) {
    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
}

if (-not ('LaptopCareStandardAccountTokenElevation' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LaptopCareStandardAccountTokenElevation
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

$callerIdentity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$callerPrincipal = [System.Security.Principal.WindowsPrincipal]::new($callerIdentity)
$callerIsAdministrator = $callerPrincipal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
$callerElevated = [LaptopCareStandardAccountTokenElevation]::IsElevated($callerIdentity.Token)
if (-not $callerIsAdministrator -or -not $callerElevated) {
    throw 'Standard-account installer validation requires an elevated administrative runner session to create and clean up the temporary local test account.'
}

$random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
function New-RandomToken {
    param([int]$Length, [string]$Alphabet)
    $builder = [System.Text.StringBuilder]::new()
    $bytes = New-Object byte[] 4
    for ($index = 0; $index -lt $Length; $index++) {
        $random.GetBytes($bytes)
        $value = [System.BitConverter]::ToUInt32($bytes, 0)
        [void]$builder.Append($Alphabet[[int]($value % [uint32]$Alphabet.Length)])
    }
    return $builder.ToString()
}

$userName = ""
do {
    $suffix = New-RandomToken -Length 8 -Alphabet '0123456789abcdef'
    $userName = "lcsa$suffix"
} while (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue)

$passwordAlphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%*-_=+'
$securePassword = [System.Security.SecureString]::new()
$plainIndex = 0
foreach ($character in (New-RandomToken -Length 28 -Alphabet $passwordAlphabet).ToCharArray()) {
    $securePassword.AppendChar($character)
}
foreach ($required in 'Aa1!'.ToCharArray()) {
    $securePassword.AppendChar($required)
}
$securePassword.MakeReadOnly()
$credential = [System.Management.Automation.PSCredential]::new($userName, $securePassword)

$sharedRoot = ""
$tempRoot = ""
$sid = ""
$accountCreated = $false
$adminMembershipVerified = $false
$childExitCode = $null
$childReportRaw = ""
$workerOutputRaw = ""
$failure = $null
$cleanupIssues = [System.Collections.Generic.List[string]]::new()

function Protect-StandardAccountText {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) {
        return ''
    }
    $protected = $Text
    if ($userName) {
        $protected = $protected -replace [regex]::Escape($userName), '<standard-test-account>'
    }
    if ($sid) {
        $protected = $protected -replace [regex]::Escape($sid), '<test-account-sid>'
    }
    if ($sharedRoot) {
        $protected = $protected -replace [regex]::Escape($sharedRoot), '<shared-test-directory>'
    }
    if ($env:COMPUTERNAME) {
        $protected = $protected -replace [regex]::Escape($env:COMPUTERNAME), '<machine>'
    }
    return $protected
}

function Invoke-TestAccountCleanup {
    $targetOwner = "$env:COMPUTERNAME\$userName"
    try {
        $ownedProcesses = @(Get-Process -IncludeUserName -ErrorAction SilentlyContinue | Where-Object { $_.UserName -ieq $targetOwner })
        foreach ($ownedProcess in $ownedProcesses) {
            try {
                Stop-Process -Id $ownedProcess.Id -Force -ErrorAction Stop
            }
            catch {
                $cleanupIssues.Add("Could not stop a temporary test-account process.")
            }
        }
    }
    catch {
        $cleanupIssues.Add("Could not enumerate temporary test-account processes.")
    }

    if ($accountCreated) {
        try {
            if (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue) {
                Remove-LocalUser -Name $userName -ErrorAction Stop
            }
        }
        catch {
            $cleanupIssues.Add("Could not remove the temporary local test account.")
        }
    }

    if ($sid) {
        $profile = $null
        for ($attempt = 0; $attempt -lt 20; $attempt++) {
            try {
                $profile = Get-CimInstance Win32_UserProfile -Filter "SID='$sid'" -ErrorAction SilentlyContinue
                if (-not $profile) {
                    break
                }
                Remove-CimInstance -InputObject $profile -ErrorAction Stop
            }
            catch {
                Start-Sleep -Milliseconds 500
            }
        }
        try {
            if (Get-CimInstance Win32_UserProfile -Filter "SID='$sid'" -ErrorAction SilentlyContinue) {
                $cleanupIssues.Add("Temporary test-account profile still exists.")
            }
        }
        catch {
            $cleanupIssues.Add("Could not verify temporary test-account profile removal.")
        }
    }

    if ($accountCreated) {
        try {
            if (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue) {
                $cleanupIssues.Add("Temporary local test account still exists.")
            }
        }
        catch {
            $cleanupIssues.Add("Could not verify temporary local test account removal.")
        }
    }

    if ($userName) {
        $profilePath = Join-Path $env:SystemDrive "Users\$userName"
        if (Test-Path -LiteralPath $profilePath) {
            try {
                Remove-Item -LiteralPath $profilePath -Recurse -Force -ErrorAction Stop
            }
            catch {
                $cleanupIssues.Add("Could not remove the temporary test-account profile directory.")
            }
            if (Test-Path -LiteralPath $profilePath) {
                $cleanupIssues.Add("Temporary test-account profile directory still exists.")
            }
        }
    }

    if ($sharedRoot -and (Test-Path -LiteralPath $sharedRoot)) {
        try {
            Remove-Item -LiteralPath $sharedRoot -Recurse -Force -ErrorAction Stop
        }
        catch {
            $cleanupIssues.Add("Could not remove the shared temporary test directory.")
        }
        if (Test-Path -LiteralPath $sharedRoot) {
            $cleanupIssues.Add("Shared temporary test directory still exists.")
        }
    }

    if ($securePassword) {
        $securePassword.Dispose()
    }
    $random.Dispose()
}

try {
    New-LocalUser -Name $userName -Password $securePassword -AccountNeverExpires -PasswordNeverExpires -UserMayNotChangePassword -Description 'Temporary LaptopCare standard-account CI test' | Out-Null
    $accountCreated = $true
    $user = Get-LocalUser -Name $userName
    $sid = $user.SID.Value

    $adminGroup = Get-LocalGroup -SID 'S-1-5-32-544'
    $adminMembers = @(Get-LocalGroupMember -Group $adminGroup.Name -ErrorAction SilentlyContinue)
    if (@($adminMembers | Where-Object { $_.SID.Value -eq $sid }).Count -ne 0) {
        throw 'The temporary test account is unexpectedly a member of the local Administrators group.'
    }
    $adminMembershipVerified = $true

    $publicRoot = (Resolve-Path -LiteralPath $env:PUBLIC).Path
    $sharedRoot = Join-Path $publicRoot ('LaptopCareSATest-' + (New-RandomToken -Length 10 -Alphabet '0123456789abcdef'))
    New-Item -ItemType Directory -Path $sharedRoot | Out-Null
    $testUserSid = [System.Security.Principal.SecurityIdentifier]::new($sid)
    $acl = Get-Acl -LiteralPath $sharedRoot
    $accessRule = [System.Security.AccessControl.FileSystemAccessRule]::new(
        $testUserSid,
        [System.Security.AccessControl.FileSystemRights]::Modify,
        [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit',
        [System.Security.AccessControl.PropagationFlags]::None,
        [System.Security.AccessControl.AccessControlType]::Allow)
    $acl.AddAccessRule($accessRule)
    Set-Acl -LiteralPath $sharedRoot -AclObject $acl

    $tempRoot = Join-Path $sharedRoot 'Temp'
    New-Item -ItemType Directory -Path $tempRoot | Out-Null
    $childInstaller = Join-Path $sharedRoot 'LaptopCare-win-x64-setup.exe'
    Copy-Item -LiteralPath $InstallerPath -Destination $childInstaller
    $childPackageToolDirectory = Join-Path $sharedRoot 'package-tool'
    New-Item -ItemType Directory -Path $childPackageToolDirectory | Out-Null
    Copy-Item -Path (Join-Path $PackageToolOutput '*') -Destination $childPackageToolDirectory -Recurse -Force
    $childPackageToolDll = Join-Path $childPackageToolDirectory 'LaptopCare.PackageTool.dll'
    $childTestScript = Join-Path $sharedRoot 'test-installer.ps1'
    Copy-Item -LiteralPath $TestScriptPath -Destination $childTestScript
    $childWorkerScript = Join-Path $sharedRoot 'standard-account-test-worker.ps1'
    Copy-Item -LiteralPath $WorkerScriptPath -Destination $childWorkerScript
    $childRecoveryScript = Join-Path $sharedRoot 'packaged-recovery-smoke.ps1'
    Copy-Item -LiteralPath $RecoverySmokeScriptPath -Destination $childRecoveryScript
    $childAppDirectory = Join-Path $sharedRoot 'app'
    New-Item -ItemType Directory -Path $childAppDirectory | Out-Null
    Copy-Item -Path (Join-Path $PackageDirectory '*') -Destination $childAppDirectory -Recurse -Force
    $childRecoveryExecutable = Join-Path $childAppDirectory 'LaptopCare.exe'
    if (-not (Test-Path -LiteralPath $childRecoveryExecutable -PathType Leaf)) {
        throw 'The copied staged package does not contain LaptopCare.exe.'
    }
    $childReport = Join-Path $sharedRoot 'child-standard-account-report.txt'
    $workerOutput = Join-Path $sharedRoot 'child-standard-account-output.txt'

    $pwshPath = (Get-Process -Id $PID).Path
    $argumentList = @(
        '-NoProfile',
        '-File', $childWorkerScript,
        '-TestScript', $childTestScript,
        '-InstallerPath', $childInstaller,
        '-PackageToolDll', $childPackageToolDll,
        '-AppVersion', $AppVersion,
        '-ReportPath', $childReport,
        '-TempRoot', $tempRoot,
        '-ExpectedAccountSid', $sid,
        '-OutputPath', $workerOutput,
        '-RecoverySmokeScript', $childRecoveryScript,
        '-RecoveryExecutable', $childRecoveryExecutable
    )
    if (-not $SkipSmokeLaunch) {
        $argumentList += '-SmokeLaunch'
    }

    $childProcess = Start-Process -FilePath $pwshPath -Credential $credential -LoadUserProfile -ArgumentList $argumentList -WorkingDirectory $sharedRoot -Wait -PassThru
    $childExitCode = $childProcess.ExitCode
    if ($null -eq $childExitCode) {
        throw 'Could not read the exit code of the standard-account test process.'
    }
    if (Test-Path -LiteralPath $childReport) {
        $childReportRaw = Get-Content -Raw -LiteralPath $childReport
    }
    if (Test-Path -LiteralPath $workerOutput) {
        $workerOutputRaw = Get-Content -Raw -LiteralPath $workerOutput
    }
    if ($childExitCode -ne 0) {
        throw "Standard-account installer test process exited with code $childExitCode."
    }
    if ([string]::IsNullOrWhiteSpace($childReportRaw)) {
        throw 'Standard-account installer test did not write its validation report.'
    }
    if ($childReportRaw -notmatch 'All installer checks passed\.') {
        throw 'Standard-account installer test report does not record a passing result.'
    }
    if ($workerOutputRaw -notmatch 'Packaged recovery smoke: all checks passed\.') {
        throw 'Packaged recovery smoke did not record a passing result.'
    }
}
catch {
    $failure = $_.Exception.Message
}
finally {
    Invoke-TestAccountCleanup
    if ($cleanupIssues.Count -gt 0) {
        $cleanupFailure = 'Cleanup failed: ' + ($cleanupIssues -join ' ')
        if ($failure) {
            $failure = "$failure $cleanupFailure"
        }
        else {
            $failure = $cleanupFailure
        }
    }
}

$installerHash = (Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash.ToLowerInvariant()
$recoverySmokePassed = (-not $failure) -and ($workerOutputRaw -match 'Packaged recovery smoke: all checks passed\.')
$finalLines = [System.Collections.Generic.List[string]]::new()
$finalLines.Add('Standard-account installer validation')
$finalLines.Add('Validation account mode: StandardAccount')
$finalLines.Add('Runner environment: disposable GitHub-hosted Windows runner')
$finalLines.Add('Test account model: temporary local standard user created per run; account name, SID and credentials are not recorded')
$finalLines.Add("Caller had Administrator role: $callerIsAdministrator")
$finalLines.Add("Caller token elevated: $callerElevated")
$finalLines.Add("Temporary local standard account created: $accountCreated")
$finalLines.Add("Temporary account confirmed outside Administrators group: $adminMembershipVerified")
$finalLines.Add("Installer SHA-256: $installerHash")
$finalLines.Add("App version: $AppVersion")
$finalLines.Add("Child process exit code: $childExitCode")
$finalLines.Add("Packaged recovery smoke passed: $recoverySmokePassed")
$finalLines.Add('Cleanup: temporary local account, profile and shared test directory removal attempted and checked by the caller')
if ($cleanupIssues.Count -gt 0) {
    $finalLines.Add('Cleanup result: FAILED')
    foreach ($issue in $cleanupIssues) {
        $finalLines.Add("Cleanup issue: $issue")
    }
}
else {
    $finalLines.Add('Cleanup result: passed')
}
if ($workerOutputRaw) {
    $finalLines.Add('')
    $finalLines.Add('Child process output:')
    foreach ($line in ($workerOutputRaw -split "`r?`n")) {
        if ($line) {
            $finalLines.Add((Protect-StandardAccountText -Text $line))
        }
    }
}
if ($childReportRaw) {
    $finalLines.Add('')
    $finalLines.Add('Child validation report:')
    foreach ($line in ($childReportRaw -split "`r?`n")) {
        $finalLines.Add((Protect-StandardAccountText -Text $line))
    }
}
if ($failure) {
    $safeFailure = Protect-StandardAccountText -Text $failure
    $finalLines.Add('')
    $finalLines.Add("ERROR: $safeFailure")
}
else {
    $finalLines.Add('')
    $finalLines.Add('All standard-account installer checks passed.')
}
[System.IO.File]::WriteAllLines($ReportPath, $finalLines, [System.Text.UTF8Encoding]::new($false))

if ($workerOutputRaw) {
    Write-Host (Protect-StandardAccountText -Text $workerOutputRaw)
}

if ($failure) {
    $safeFailure = Protect-StandardAccountText -Text $failure
    if ($childReportRaw) {
        $reportTail = @($childReportRaw -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 12) -join ' | '
        $reportTail = Protect-StandardAccountText -Text $reportTail
        if ($reportTail.Length -gt 1800) { $reportTail = $reportTail.Substring($reportTail.Length - 1800) }
        Write-Output "::error title=Standard-account child report tail::$reportTail"
    }
    if ($workerOutputRaw) {
        $outputTail = @($workerOutputRaw -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 12) -join ' | '
        $outputTail = Protect-StandardAccountText -Text $outputTail
        if ($outputTail.Length -gt 1800) { $outputTail = $outputTail.Substring($outputTail.Length - 1800) }
        Write-Output "::error title=Standard-account child output tail::$outputTail"
    }
    $recoveryFailureMatch = [regex]::Match($workerOutputRaw, 'PACKAGED_RECOVERY_SMOKE_ERROR: ([^\r\n]+)')
    if ($recoveryFailureMatch.Success) {
        $safeRecoveryFailure = Protect-StandardAccountText -Text $recoveryFailureMatch.Groups[1].Value.Trim()
        if ($safeRecoveryFailure.Length -gt 1800) { $safeRecoveryFailure = $safeRecoveryFailure.Substring(0, 1800) }
        Write-Output "::error title=Packaged recovery smoke failed::$safeRecoveryFailure"
    }
    Write-Output "::error title=Standard-account installer validation failed::$safeFailure"
    throw $safeFailure
}

Write-Output "::notice title=Standard-account installer validation passed::Temporary local standard account; Administrator role in token: False; Elevated: False; child exit code: 0; packaged recovery smoke passed: True"
