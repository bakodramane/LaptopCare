param(
    [string]$PortableZip = "",
    [string]$PortableChecksum = "",
    [string]$MeasurementToolDll = "",
    [string]$ReportDirectory = "",
    [int]$Samples = 3,
    [int]$SettleSeconds = 10,
    [int]$IdleSeconds = 15,
    [int]$StartupTimeoutSeconds = 30,
    [int]$CloseTimeoutSeconds = 10
)

# Opt-in startup and idle measurement for the verified portable package. It runs
# only on a disposable GitHub-hosted Windows runner, creates a temporary standard
# local account with a fresh profile, measures the extracted packaged executable
# and removes only harness-owned resources afterwards.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if ([System.Environment]::OSVersion.Platform -ne [System.PlatformID]::Win32NT) {
    throw 'Startup and idle measurement requires Windows.'
}
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Startup and idle measurement creates a temporary local Windows account and is allowed only on a disposable GitHub-hosted runner (GITHUB_ACTIONS=true, RUNNER_ENVIRONMENT=github-hosted).'
}
if ($Samples -lt 1 -or $Samples -gt 10) {
    throw 'Samples must be between 1 and 10.'
}
if ($SettleSeconds -lt 1 -or $SettleSeconds -gt 120 -or $IdleSeconds -lt 1 -or $IdleSeconds -gt 120) {
    throw 'SettleSeconds and IdleSeconds must be between 1 and 120.'
}
if ($StartupTimeoutSeconds -lt 1 -or $StartupTimeoutSeconds -gt 120 -or $CloseTimeoutSeconds -lt 1 -or $CloseTimeoutSeconds -gt 60) {
    throw 'StartupTimeoutSeconds must be 1..120 and CloseTimeoutSeconds must be 1..60.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $PortableZip) {
    $PortableZip = Join-Path $repoRoot 'artifacts\LaptopCare-win-x64-portable.zip'
}
if (-not $PortableChecksum) {
    $PortableChecksum = "$PortableZip.sha256"
}
if (-not $MeasurementToolDll) {
    $MeasurementToolDll = Join-Path $repoRoot 'tools\LaptopCare.MeasurementTool\bin\Release\net10.0\LaptopCare.MeasurementTool.dll'
}
if (-not $ReportDirectory) {
    $ReportDirectory = Join-Path $repoRoot 'artifacts\performance'
}
if (-not (Test-Path -LiteralPath $PortableZip -PathType Leaf)) {
    throw 'The verified portable package ZIP was not found.'
}
if (-not (Test-Path -LiteralPath $PortableChecksum -PathType Leaf)) {
    throw 'The portable package checksum sidecar was not found.'
}
if (-not (Test-Path -LiteralPath $MeasurementToolDll -PathType Leaf)) {
    throw 'The built measurement tool was not found.'
}
$PortableZip = (Resolve-Path -LiteralPath $PortableZip).Path
$PortableChecksum = (Resolve-Path -LiteralPath $PortableChecksum).Path
$MeasurementToolDll = (Resolve-Path -LiteralPath $MeasurementToolDll).Path
$workerScriptPath = Join-Path $PSScriptRoot 'measure-startup-idle-worker.ps1'
if (-not (Test-Path -LiteralPath $workerScriptPath -PathType Leaf)) {
    throw 'The measurement worker script was not found.'
}
if (-not (Test-Path -LiteralPath $ReportDirectory)) {
    New-Item -ItemType Directory -Force -Path $ReportDirectory | Out-Null
}
$ReportDirectory = (Resolve-Path -LiteralPath $ReportDirectory).Path

$sidecarText = (Get-Content -Raw -LiteralPath $PortableChecksum).Trim()
$sidecarMatch = [regex]::Match($sidecarText, '^([0-9a-fA-F]{64})\s+(\S+)')
if (-not $sidecarMatch.Success) {
    throw 'The portable package checksum sidecar is invalid.'
}
$expectedZipHash = $sidecarMatch.Groups[1].Value.ToLowerInvariant()
$actualZipHash = (Get-FileHash -LiteralPath $PortableZip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualZipHash -ne $expectedZipHash) {
    throw 'The portable package ZIP does not match its checksum sidecar.'
}

if (-not ('LaptopCareMeasurementTokenElevation' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LaptopCareMeasurementTokenElevation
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
$callerElevated = [LaptopCareMeasurementTokenElevation]::IsElevated($callerIdentity.Token)
if (-not $callerIsAdministrator -or -not $callerElevated) {
    throw 'Startup and idle measurement requires an elevated administrative runner session to create and clean up the temporary local measurement account.'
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
    $userName = "lcmp$suffix"
} while (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue)

$passwordAlphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%*-_=+'
$securePassword = [System.Security.SecureString]::new()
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
$jsonText = ""
$summaryText = ""
$failure = $null
$cleanupIssues = [System.Collections.Generic.List[string]]::new()

function Protect-MeasurementText {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) {
        return ''
    }
    $protected = $Text
    if ($userName) {
        $protected = $protected -replace [regex]::Escape($userName), '<measurement-account>'
    }
    if ($sid) {
        $protected = $protected -replace [regex]::Escape($sid), '<measurement-sid>'
    }
    return $protected
}

function Format-InvariantNumber {
    param($Value, [string]$Format = '0.###')
    if ($null -eq $Value) {
        return 'n/a'
    }
    return ([double]$Value).ToString($Format, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Get-NotNullValue {
    param($Object, [string]$Name)
    if ($null -eq $Object) {
        return $null
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $null
    }
    return $property.Value
}

function Invoke-MeasurementCleanup {
    $targetOwner = "$env:COMPUTERNAME\$userName"
    try {
        $ownedProcesses = @(Get-Process -IncludeUserName -ErrorAction SilentlyContinue | Where-Object { $_.UserName -ieq $targetOwner })
        foreach ($ownedProcess in $ownedProcesses) {
            try {
                Stop-Process -Id $ownedProcess.Id -Force -ErrorAction Stop
            }
            catch {
                $cleanupIssues.Add('Could not stop a temporary measurement account process.')
            }
        }
    }
    catch {
        $cleanupIssues.Add('Could not enumerate temporary measurement account processes.')
    }

    if ($accountCreated) {
        try {
            if (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue) {
                Remove-LocalUser -Name $userName -ErrorAction Stop
            }
        }
        catch {
            $cleanupIssues.Add('Could not remove the temporary local measurement account.')
        }
    }

    if ($sid) {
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
                $cleanupIssues.Add('The temporary measurement profile still exists.')
            }
        }
        catch {
            $cleanupIssues.Add('Could not verify temporary measurement profile removal.')
        }
    }

    if ($accountCreated) {
        try {
            if (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue) {
                $cleanupIssues.Add('The temporary local measurement account still exists.')
            }
        }
        catch {
            $cleanupIssues.Add('Could not verify temporary local measurement account removal.')
        }
    }

    if ($userName) {
        $profilePath = Join-Path $env:SystemDrive "Users\$userName"
        if (Test-Path -LiteralPath $profilePath) {
            try {
                Remove-Item -LiteralPath $profilePath -Recurse -Force -ErrorAction Stop
            }
            catch {
                $cleanupIssues.Add('Could not remove the temporary measurement profile directory.')
            }
            if (Test-Path -LiteralPath $profilePath) {
                $cleanupIssues.Add('The temporary measurement profile directory still exists.')
            }
        }
    }

    if ($sharedRoot -and (Test-Path -LiteralPath $sharedRoot)) {
        try {
            Remove-Item -LiteralPath $sharedRoot -Recurse -Force -ErrorAction Stop
        }
        catch {
            $cleanupIssues.Add('Could not remove the shared temporary measurement directory.')
        }
        if (Test-Path -LiteralPath $sharedRoot) {
            $cleanupIssues.Add('The shared temporary measurement directory still exists.')
        }
    }

    if ($securePassword) {
        $securePassword.Dispose()
    }
    $random.Dispose()
}

try {
    $stage = 'create-account'
    New-LocalUser -Name $userName -Password $securePassword -AccountNeverExpires -PasswordNeverExpires -UserMayNotChangePassword -Description 'Temporary LaptopCare CI measurement' | Out-Null
    $accountCreated = $true
    $user = Get-LocalUser -Name $userName
    $sid = $user.SID.Value

    $adminGroup = Get-LocalGroup -SID 'S-1-5-32-544'
    $adminMembers = @(Get-LocalGroupMember -Group $adminGroup.Name -ErrorAction SilentlyContinue)
    if (@($adminMembers | Where-Object { $_.SID.Value -eq $sid }).Count -ne 0) {
        throw 'The temporary measurement account is unexpectedly a member of the local Administrators group.'
    }
    $adminMembershipVerified = $true

    $stage = 'prepare-workspace'
    $publicRoot = (Resolve-Path -LiteralPath $env:PUBLIC).Path
    $sharedRoot = Join-Path $publicRoot ('LaptopCareMeasure-' + (New-RandomToken -Length 10 -Alphabet '0123456789abcdef'))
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
    $childZip = Join-Path $sharedRoot 'LaptopCare-win-x64-portable.zip'
    Copy-Item -LiteralPath $PortableZip -Destination $childZip
    $childToolDirectory = Join-Path $sharedRoot 'measurement-tool'
    New-Item -ItemType Directory -Path $childToolDirectory | Out-Null
    Copy-Item -Path (Join-Path (Split-Path -Parent $MeasurementToolDll) '*') -Destination $childToolDirectory -Recurse -Force
    $childToolDll = Join-Path $childToolDirectory 'LaptopCare.MeasurementTool.dll'
    $childWorkerScript = Join-Path $sharedRoot 'measure-startup-idle-worker.ps1'
    Copy-Item -LiteralPath $workerScriptPath -Destination $childWorkerScript
    $appDirectory = Join-Path $sharedRoot 'app'
    Expand-Archive -LiteralPath $childZip -DestinationPath $appDirectory -Force
    $childExecutable = Join-Path $appDirectory 'LaptopCare.exe'
    if (-not (Test-Path -LiteralPath $childExecutable -PathType Leaf)) {
        throw 'The extracted portable package does not contain LaptopCare.exe.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $appDirectory 'package-manifest.json') -PathType Leaf)) {
        throw 'The extracted portable package does not contain package-manifest.json.'
    }
    $outputJson = Join-Path $sharedRoot 'startup-idle-results.json'
    $outputSummary = Join-Path $sharedRoot 'startup-idle-summary.txt'
    $workerOutput = Join-Path $sharedRoot 'worker-output.txt'

    $stage = 'run-measurement-worker'
    $pwshPath = (Get-Process -Id $PID).Path
    $argumentList = @(
        '-NoProfile',
        '-File', $childWorkerScript,
        '-ExecutablePath', $childExecutable,
        '-ToolDll', $childToolDll,
        '-OutputJson', $outputJson,
        '-OutputSummary', $outputSummary,
        '-WorkerOutput', $workerOutput,
        '-ExpectedAccountSid', $sid,
        '-Samples', $Samples,
        '-SettleMilliseconds', ($SettleSeconds * 1000),
        '-IdleMilliseconds', ($IdleSeconds * 1000),
        '-StartupTimeoutMilliseconds', ($StartupTimeoutSeconds * 1000),
        '-CloseTimeoutMilliseconds', ($CloseTimeoutSeconds * 1000)
    )
    $childProcess = Start-Process -FilePath $pwshPath -Credential $credential -LoadUserProfile -ArgumentList $argumentList -WorkingDirectory $sharedRoot -Wait -PassThru
    $childExitCode = $childProcess.ExitCode
    if ($null -eq $childExitCode) {
        throw 'Could not read the exit code of the measurement worker.'
    }

    $stage = 'read-results'
    if (Test-Path -LiteralPath $outputJson -PathType Leaf) {
        $jsonText = Get-Content -Raw -LiteralPath $outputJson
    }
    if (Test-Path -LiteralPath $outputSummary -PathType Leaf) {
        $summaryText = Get-Content -Raw -LiteralPath $outputSummary
    }
}
catch {
    if (-not $failure) {
        if ($stage -in @('create-account', 'prepare-workspace', 'run-measurement-worker', 'read-results')) {
            $safeMessage = $_.Exception.Message
            if ($stage -eq 'create-account' -or $stage -eq 'prepare-workspace' -or $stage -eq 'run-measurement-worker' -or $stage -eq 'read-results') {
                if ($safeMessage -match '[A-Za-z]:\\|\\\\|/') {
                    $safeMessage = "Measurement harness failed at stage $stage."
                }
            }
            $failure = $safeMessage
        }
        else {
            $failure = 'Measurement harness failed.'
        }
    }
}
finally {
    Invoke-MeasurementCleanup
    if ($cleanupIssues.Count -gt 0) {
        $cleanupFailure = 'Measurement cleanup failed: ' + ($cleanupIssues -join ' ')
        if ($failure) {
            $failure = "$failure $cleanupFailure"
        }
        else {
            $failure = $cleanupFailure
        }
    }
}

$resultsPath = Join-Path $ReportDirectory 'startup-idle-results.json'
$summaryPath = Join-Path $ReportDirectory 'startup-idle-summary.txt'
$parsedReport = $null
if (-not [string]::IsNullOrWhiteSpace($jsonText)) {
    try {
        $parsedReport = $jsonText | ConvertFrom-Json
    }
    catch {
        $parsedReport = $null
    }
}

if ($null -eq $parsedReport -or -not (Get-NotNullValue $parsedReport 'measurementStatus')) {
    if (-not $failure) {
        $failure = "The measurement tool did not produce a valid result (worker exit code: $childExitCode)."
    }
    $jsonText = @'
{
  "schemaVersion": 1,
  "kind": "startup-idle-measurement",
  "measurementStatus": "Failed",
  "failureCode": "HarnessFailedBeforeReport",
  "failureDetails": [
    "The measurement harness did not produce a valid measurement report."
  ]
}
'@
    $summaryText = "LaptopCare startup and idle measurement`nStatus: Failed`nFailure code: HarnessFailedBeforeReport`nThe measurement harness did not produce a valid measurement report. No application measurement was recorded.`n"
}
elseif ($parsedReport.measurementStatus -ne 'Passed') {
    if (-not $failure) {
        $failure = "Startup and idle measurement failed (failureCode=$($parsedReport.failureCode))."
    }
}
if ($childExitCode -ne 0 -and -not $failure) {
    $failure = "The measurement worker exited with code $childExitCode."
}
if ($cleanupIssues.Count -gt 0) {
    $summaryText = $summaryText.TrimEnd() + "`nHarness cleanup: Failed (see CI log).`n"
}

[System.IO.File]::WriteAllText($resultsPath, $jsonText, [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText($summaryPath, (Protect-MeasurementText -Text $summaryText), [System.Text.UTF8Encoding]::new($false))

if ($null -ne $parsedReport -and (Get-NotNullValue $parsedReport 'measurementStatus')) {
    $app = Get-NotNullValue $parsedReport 'application'
    $envInfo = Get-NotNullValue $parsedReport 'environment'
    $method = Get-NotNullValue $parsedReport 'methodology'
    $summary = Get-NotNullValue $parsedReport 'summary'
    $observations = Get-NotNullValue $parsedReport 'performanceObservations'
    $comparisons = Get-NotNullValue $observations 'comparisons'
    $startup = Get-NotNullValue $summary 'startupMilliseconds'
    $repeatStartup = Get-NotNullValue $summary 'repeatStartupMilliseconds'
    $memory = Get-NotNullValue $summary 'settledPrivateMemoryBytes'
    $cpu = Get-NotNullValue $summary 'averageIdleCpuPercent'
    $startupComparison = Get-NotNullValue $comparisons 'startupMilliseconds'
    $memoryComparison = Get-NotNullValue $comparisons 'settledPrivateMemoryMiB'
    $cpuComparison = Get-NotNullValue $comparisons 'averageIdleCpuPercent'
    $completedCount = if ($null -ne $startup) { Get-NotNullValue $startup 'count' } else { 0 }
    $memoryMedianMiB = if ($null -ne $memory) { [double](Get-NotNullValue $memory 'median') / (1024.0 * 1024.0) } else { $null }
    $sampleDetails = @(foreach ($sample in @(Get-NotNullValue $parsedReport 'samples')) {
        "$((Get-NotNullValue $sample 'sampleIndex')):$((Get-NotNullValue $sample 'launchKind')):$((Get-NotNullValue $sample 'outcome')):startupMs=$(Format-InvariantNumber (Get-NotNullValue $sample 'startupMilliseconds')):memBytes=$(Get-NotNullValue $sample 'settledPrivateMemoryBytes'):cpuPct=$(Format-InvariantNumber (Get-NotNullValue $sample 'averageIdleCpuPercent'))"
    }) -join ' | '
    $noticeParts = @(
        "Status=$(Get-NotNullValue $parsedReport 'measurementStatus')",
        "failureCode=$(Get-NotNullValue $parsedReport 'failureCode')",
        "app=$(Get-NotNullValue $app 'name') $(Get-NotNullValue $app 'version')",
        "commit=$(Get-NotNullValue $app 'sourceCommit')",
        "runtime=$((Get-NotNullValue $app 'runtimeMicrosoftNetCoreApp'))/$((Get-NotNullValue $app 'runtimeMicrosoftWindowsDesktopApp'))",
        "os=$(Get-NotNullValue $envInfo 'osVersion')",
        "logicalProcessors=$(Get-NotNullValue $envInfo 'logicalProcessorCount')",
        "totalMemoryBytes=$(Get-NotNullValue $envInfo 'totalPhysicalMemoryBytes')",
        "availableMemoryBytesAtStart=$(Get-NotNullValue $envInfo 'availablePhysicalMemoryBytesAtStart')",
        "privilegeContext=$(Get-NotNullValue $envInfo 'privilegeContext')",
        "samples=$completedCount/$(Get-NotNullValue $method 'requestedSampleCount')",
        "startupMedianMs=$(Format-InvariantNumber (Get-NotNullValue $startup 'median'))",
        "startupMinMs=$(Format-InvariantNumber (Get-NotNullValue $startup 'min'))",
        "startupMaxMs=$(Format-InvariantNumber (Get-NotNullValue $startup 'max'))",
        "firstStartupMs=$(Format-InvariantNumber (Get-NotNullValue $summary 'firstMeasuredStartupMilliseconds'))",
        "repeatStartupMedianMs=$(Format-InvariantNumber (Get-NotNullValue $repeatStartup 'median'))",
        "settledPrivateMemoryMedianMiB=$(Format-InvariantNumber $memoryMedianMiB)",
        "averageIdleCpuMedianPercent=$(Format-InvariantNumber (Get-NotNullValue $cpu 'median'))",
        "settleMs=$(Get-NotNullValue $method 'settlingIntervalMilliseconds')",
        "idleMs=$(Get-NotNullValue $method 'idleIntervalMilliseconds')",
        "documentedTargetConfiguration=$(Get-NotNullValue $observations 'runnerIsDocumentedTargetConfiguration')",
        "startupComparison=$(Get-NotNullValue $startupComparison 'comparison')",
        "memoryComparison=$(Get-NotNullValue $memoryComparison 'comparison')",
        "cpuComparison=$(Get-NotNullValue $cpuComparison 'comparison')",
        "samplesDetail=$sampleDetails"
    )
    $notice = Protect-MeasurementText -Text ($noticeParts -join '; ')
    Write-Output "::notice title=Startup and idle measurement summary::$notice"
}

if ($failure) {
    $safeFailure = Protect-MeasurementText -Text $failure
    if ($safeFailure -match '[A-Za-z]:\\|\\\\|/') {
        $safeFailure = 'Startup and idle measurement failed; see the uploaded results and CI stage.'
    }
    Write-Output "::error title=Startup and idle measurement failed::$safeFailure"
    throw $safeFailure
}

Write-Output '::notice title=Startup and idle measurement completed::Measurement passed its validity checks. Roadmap target comparisons are informational only.'
