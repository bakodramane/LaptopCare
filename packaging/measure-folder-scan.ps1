param(
    [string]$ScanToolDll = "",
    [string]$SourceCommit = "",
    [string]$ApplicationVersion = "",
    [string]$ReportDirectory = "",
    [int]$FullScanSamples = 3,
    [int]$CancellationSamples = 3,
    [int]$MemoryIntervalMilliseconds = 20,
    [int]$ScanTimeoutSeconds = 60,
    [int]$CancellationTimeoutSeconds = 10,
    [int]$MaxConcurrency = 4,
    [int]$FixtureSeed = 20261219
)

# Opt-in service-level folder-scan measurement. It runs only on a disposable
# GitHub-hosted Windows runner, creates a temporary standard local account with
# a fresh profile, runs the production scan service and Windows adapter on a
# deterministic synthetic fixture inside the account's temporary directory and
# removes only harness-owned resources afterwards.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if ([System.Environment]::OSVersion.Platform -ne [System.PlatformID]::Win32NT) {
    throw 'Folder-scan measurement requires Windows.'
}
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Folder-scan measurement creates a temporary local Windows account and is allowed only on a disposable GitHub-hosted runner (GITHUB_ACTIONS=true, RUNNER_ENVIRONMENT=github-hosted).'
}
if ($FullScanSamples -lt 1 -or $FullScanSamples -gt 10 -or $CancellationSamples -lt 1 -or $CancellationSamples -gt 10) {
    throw 'FullScanSamples and CancellationSamples must be between 1 and 10.'
}
if ($MemoryIntervalMilliseconds -lt 1 -or $MemoryIntervalMilliseconds -gt 1000) {
    throw 'MemoryIntervalMilliseconds must be between 1 and 1000.'
}
if ($ScanTimeoutSeconds -lt 1 -or $ScanTimeoutSeconds -gt 300 -or $CancellationTimeoutSeconds -lt 1 -or $CancellationTimeoutSeconds -gt 60) {
    throw 'ScanTimeoutSeconds must be 1..300 and CancellationTimeoutSeconds must be 1..60.'
}
if ($MaxConcurrency -lt 2 -or $MaxConcurrency -gt 8) {
    throw 'MaxConcurrency must be between 2 and 8.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $ScanToolDll) {
    $ScanToolDll = Join-Path $repoRoot 'tools\LaptopCare.ScanMeasurementTool\bin\Release\net10.0-windows\LaptopCare.ScanMeasurementTool.dll'
}
if (-not $SourceCommit) {
    $SourceCommit = $env:GITHUB_SHA
}
if ([string]::IsNullOrWhiteSpace($SourceCommit) -or $SourceCommit -cnotmatch '^[0-9a-f]{40}$') {
    throw 'A full lowercase 40-character source commit SHA is required.'
}
if (-not $ApplicationVersion) {
    $manifestPath = Join-Path $repoRoot 'artifacts\portable-package\package-manifest.json'
    if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
        $manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
        $ApplicationVersion = $manifest.version
    }
}
if ([string]::IsNullOrWhiteSpace($ApplicationVersion) -or $ApplicationVersion.Length -gt 100) {
    throw 'An application version is required.'
}
if (-not $ReportDirectory) {
    $ReportDirectory = Join-Path $repoRoot 'artifacts\performance'
}
if (-not (Test-Path -LiteralPath $ScanToolDll -PathType Leaf)) {
    throw 'The built scan measurement tool was not found.'
}
$ScanToolDll = (Resolve-Path -LiteralPath $ScanToolDll).Path
$ScanToolDirectory = Split-Path -Parent $ScanToolDll
$workerScriptPath = Join-Path $PSScriptRoot 'measure-folder-scan-worker.ps1'
if (-not (Test-Path -LiteralPath $workerScriptPath -PathType Leaf)) {
    throw 'The folder-scan measurement worker script was not found.'
}
if (-not (Test-Path -LiteralPath $ReportDirectory)) {
    New-Item -ItemType Directory -Force -Path $ReportDirectory | Out-Null
}
$ReportDirectory = (Resolve-Path -LiteralPath $ReportDirectory).Path

if (-not ('LaptopCareScanMeasurementTokenElevation' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LaptopCareScanMeasurementTokenElevation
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
$callerElevated = [LaptopCareScanMeasurementTokenElevation]::IsElevated($callerIdentity.Token)
if (-not $callerIsAdministrator -or -not $callerElevated) {
    throw 'Folder-scan measurement requires an elevated administrative runner session to create and clean up the temporary local measurement account.'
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
    $userName = "lcsm$suffix"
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
$sid = ""
$accountCreated = $false
$adminMembershipVerified = $false
$childExitCode = $null
$jsonText = ""
$summaryText = ""
$failure = $null
$cleanupIssues = [System.Collections.Generic.List[string]]::new()

function Protect-ScanMeasurementText {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) {
        return ''
    }
    $protected = $Text
    if ($userName) {
        $protected = $protected -replace [regex]::Escape($userName), '<scan-measurement-account>'
    }
    if ($sid) {
        $protected = $protected -replace [regex]::Escape($sid), '<scan-measurement-sid>'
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

function Invoke-ScanMeasurementCleanup {
    $targetOwner = "$env:COMPUTERNAME\$userName"
    try {
        $ownedProcesses = @(Get-Process -IncludeUserName -ErrorAction SilentlyContinue | Where-Object { $_.UserName -ieq $targetOwner })
        foreach ($ownedProcess in $ownedProcesses) {
            try {
                Stop-Process -Id $ownedProcess.Id -Force -ErrorAction Stop
            }
            catch {
                $cleanupIssues.Add('Could not stop a temporary scan-measurement account process.')
            }
        }
    }
    catch {
        $cleanupIssues.Add('Could not enumerate temporary scan-measurement account processes.')
    }

    if ($accountCreated) {
        try {
            if (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue) {
                Remove-LocalUser -Name $userName -ErrorAction Stop
            }
        }
        catch {
            $cleanupIssues.Add('Could not remove the temporary local scan-measurement account.')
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
                $cleanupIssues.Add('The temporary scan-measurement profile still exists.')
            }
        }
        catch {
            $cleanupIssues.Add('Could not verify temporary scan-measurement profile removal.')
        }
    }

    if ($accountCreated) {
        try {
            if (Get-LocalUser -Name $userName -ErrorAction SilentlyContinue) {
                $cleanupIssues.Add('The temporary local scan-measurement account still exists.')
            }
        }
        catch {
            $cleanupIssues.Add('Could not verify temporary local scan-measurement account removal.')
        }
    }

    if ($userName) {
        $profilePath = Join-Path $env:SystemDrive "Users\$userName"
        if (Test-Path -LiteralPath $profilePath) {
            try {
                Remove-Item -LiteralPath $profilePath -Recurse -Force -ErrorAction Stop
            }
            catch {
                $cleanupIssues.Add('Could not remove the temporary scan-measurement profile directory.')
            }
            if (Test-Path -LiteralPath $profilePath) {
                $cleanupIssues.Add('The temporary scan-measurement profile directory still exists.')
            }
        }
    }

    if ($sharedRoot -and (Test-Path -LiteralPath $sharedRoot)) {
        try {
            Remove-Item -LiteralPath $sharedRoot -Recurse -Force -ErrorAction Stop
        }
        catch {
            $cleanupIssues.Add('Could not remove the shared temporary scan-measurement directory.')
        }
        if (Test-Path -LiteralPath $sharedRoot) {
            $cleanupIssues.Add('The shared temporary scan-measurement directory still exists.')
        }
    }

    if ($securePassword) {
        $securePassword.Dispose()
    }
    $random.Dispose()
}

try {
    $stage = 'create-account'
    New-LocalUser -Name $userName -Password $securePassword -AccountNeverExpires -PasswordNeverExpires -UserMayNotChangePassword -Description 'Temporary LaptopCare CI scan measurement' | Out-Null
    $accountCreated = $true
    $user = Get-LocalUser -Name $userName
    $sid = $user.SID.Value

    $adminGroup = Get-LocalGroup -SID 'S-1-5-32-544'
    $adminMembers = @(Get-LocalGroupMember -Group $adminGroup.Name -ErrorAction SilentlyContinue)
    if (@($adminMembers | Where-Object { $_.SID.Value -eq $sid }).Count -ne 0) {
        throw 'The temporary scan-measurement account is unexpectedly a member of the local Administrators group.'
    }
    $adminMembershipVerified = $true

    $stage = 'prepare-workspace'
    $publicRoot = (Resolve-Path -LiteralPath $env:PUBLIC).Path
    $sharedRoot = Join-Path $publicRoot ('LaptopCareScanMeasure-' + (New-RandomToken -Length 10 -Alphabet '0123456789abcdef'))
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

    $childToolDirectory = Join-Path $sharedRoot 'scan-measurement-tool'
    New-Item -ItemType Directory -Path $childToolDirectory | Out-Null
    Copy-Item -Path (Join-Path $ScanToolDirectory '*') -Destination $childToolDirectory -Recurse -Force
    $childToolDll = Join-Path $childToolDirectory 'LaptopCare.ScanMeasurementTool.dll'
    if (-not (Test-Path -LiteralPath $childToolDll -PathType Leaf)) {
        throw 'The copied scan measurement tool was not found.'
    }
    $childWorkerScript = Join-Path $sharedRoot 'measure-folder-scan-worker.ps1'
    Copy-Item -LiteralPath $workerScriptPath -Destination $childWorkerScript
    $outputJson = Join-Path $sharedRoot 'folder-scan-results.json'
    $outputSummary = Join-Path $sharedRoot 'folder-scan-summary.txt'
    $workerOutput = Join-Path $sharedRoot 'worker-output.txt'

    $stage = 'run-measurement-worker'
    $pwshPath = (Get-Process -Id $PID).Path
    $argumentList = @(
        '-NoProfile',
        '-File', $childWorkerScript,
        '-ToolDll', $childToolDll,
        '-OutputJson', $outputJson,
        '-OutputSummary', $outputSummary,
        '-WorkerOutput', $workerOutput,
        '-ExpectedAccountSid', $sid,
        '-SourceCommit', $SourceCommit,
        '-ApplicationVersion', $ApplicationVersion,
        '-FullScanSamples', $FullScanSamples,
        '-CancellationSamples', $CancellationSamples,
        '-MemoryIntervalMilliseconds', $MemoryIntervalMilliseconds,
        '-ScanTimeoutMilliseconds', ($ScanTimeoutSeconds * 1000),
        '-CancellationTimeoutMilliseconds', ($CancellationTimeoutSeconds * 1000),
        '-MaxConcurrency', $MaxConcurrency,
        '-FixtureSeed', $FixtureSeed
    )
    $childProcess = Start-Process -FilePath $pwshPath -Credential $credential -LoadUserProfile -ArgumentList $argumentList -WorkingDirectory $sharedRoot -Wait -PassThru
    $childExitCode = $childProcess.ExitCode
    if ($null -eq $childExitCode) {
        throw 'Could not read the exit code of the folder-scan measurement worker.'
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
            if ($safeMessage -match '[A-Za-z]:\\|\\\\|/') {
                $safeMessage = "Folder-scan measurement harness failed at stage $stage."
            }
            $failure = $safeMessage
        }
        else {
            $failure = 'Folder-scan measurement harness failed.'
        }
    }
}
finally {
    Invoke-ScanMeasurementCleanup
    if ($cleanupIssues.Count -gt 0) {
        $cleanupFailure = 'Folder-scan measurement cleanup failed: ' + ($cleanupIssues -join ' ')
        if ($failure) {
            $failure = "$failure $cleanupFailure"
        }
        else {
            $failure = $cleanupFailure
        }
    }
}

$resultsPath = Join-Path $ReportDirectory 'folder-scan-results.json'
$summaryPath = Join-Path $ReportDirectory 'folder-scan-summary.txt'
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
        $failure = "The folder-scan measurement tool did not produce a valid result (worker exit code: $childExitCode)."
    }
    $jsonText = @'
{
  "schemaVersion": 1,
  "kind": "folder-scan-measurement",
  "measurementStatus": "Failed",
  "failureCode": "HarnessFailedBeforeReport",
  "failureDetails": [
    "The folder-scan measurement harness did not produce a valid measurement report."
  ]
}
'@
    $summaryText = "LaptopCare folder-scan measurement (service-level)`nStatus: Failed`nFailure code: HarnessFailedBeforeReport`nThe folder-scan measurement harness did not produce a valid measurement report. No scan measurement was recorded.`n"
}
elseif ($parsedReport.measurementStatus -ne 'Passed') {
    if (-not $failure) {
        $failure = "Folder-scan measurement failed (failureCode=$($parsedReport.failureCode))."
    }
}
if ($childExitCode -ne 0 -and -not $failure) {
    $failure = "The folder-scan measurement worker exited with code $childExitCode."
}
if ($cleanupIssues.Count -gt 0) {
    $summaryText = $summaryText.TrimEnd() + "`nHarness cleanup: Failed (see CI log).`n"
}

[System.IO.File]::WriteAllText($resultsPath, $jsonText, [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText($summaryPath, (Protect-ScanMeasurementText -Text $summaryText), [System.Text.UTF8Encoding]::new($false))

$cleanupResult = if ($cleanupIssues.Count -gt 0) { 'failed' } else { 'passed' }
if ($null -ne $parsedReport -and (Get-NotNullValue $parsedReport 'measurementStatus')) {
    $app = Get-NotNullValue $parsedReport 'application'
    $envInfo = Get-NotNullValue $parsedReport 'environment'
    $fixture = Get-NotNullValue $parsedReport 'fixture'
    $method = Get-NotNullValue $parsedReport 'methodology'
    $summary = Get-NotNullValue $parsedReport 'summary'
    $observations = Get-NotNullValue $parsedReport 'observations'
    $full = Get-NotNullValue $summary 'fullScanMilliseconds'
    $fullPeak = Get-NotNullValue $summary 'fullScanPeakPrivateMemoryBytes'
    $cancel = Get-NotNullValue $summary 'cancellationLatencyMilliseconds'
    $cancelPeak = Get-NotNullValue $summary 'cancellationPeakPrivateMemoryBytes'
    $fullCount = if ($null -ne $full) { Get-NotNullValue $full 'count' } else { 0 }
    $cancelCount = if ($null -ne $cancel) { Get-NotNullValue $cancel 'count' } else { 0 }
    $fullPeakMedianMiB = if ($null -ne $fullPeak) { [double](Get-NotNullValue $fullPeak 'median') / (1024.0 * 1024.0) } else { $null }
    $sampleDetails = @(foreach ($sample in @(Get-NotNullValue $parsedReport 'samples')) {
        "$((Get-NotNullValue $sample 'sampleIndex')):$((Get-NotNullValue $sample 'sampleKind')):$((Get-NotNullValue $sample 'outcome')):scanMs=$(Format-InvariantNumber (Get-NotNullValue $sample 'scanMilliseconds')):peakMemBytes=$(Get-NotNullValue $sample 'peakPrivateMemoryBytes'):files=$(Get-NotNullValue $sample 'filesScanned'):dirs=$(Get-NotNullValue $sample 'directoriesScanned'):result=$(Get-NotNullValue $sample 'resultOutcome'):progressBeforeCancel=$(Get-NotNullValue $sample 'progressObservedBeforeCancel'):activeAtCancel=$(Get-NotNullValue $sample 'scanWasActiveAtCancellation'):cancelLatencyMs=$(Format-InvariantNumber (Get-NotNullValue $sample 'cancellationLatencyMilliseconds')):gate=$(Get-NotNullValue $sample 'scanGateReleased'):failure=$((Get-NotNullValue $sample 'failureStage'))/$((Get-NotNullValue $sample 'failureKind'))"
    }) -join ' | '
    $noticeParts = @(
        "Status=$(Get-NotNullValue $parsedReport 'measurementStatus')",
        "failureCode=$(Get-NotNullValue $parsedReport 'failureCode')",
        "measurementScope=$(Get-NotNullValue $app 'measurementScope')",
        "app=LaptopCare $(Get-NotNullValue $app 'version')",
        "commit=$(Get-NotNullValue $app 'sourceCommit')",
        "runtime=$(Get-NotNullValue $app 'runtimeVersion')",
        "scanServiceAssemblyVersion=$(Get-NotNullValue $app 'scanServiceAssemblyVersion')",
        "os=$(Get-NotNullValue $envInfo 'osVersion')",
        "logicalProcessors=$(Get-NotNullValue $envInfo 'logicalProcessorCount')",
        "totalMemoryBytes=$(Get-NotNullValue $envInfo 'totalPhysicalMemoryBytes')",
        "availableMemoryBytesAtStart=$(Get-NotNullValue $envInfo 'availablePhysicalMemoryBytesAtStart')",
        "privilegeContext=$(Get-NotNullValue $envInfo 'privilegeContext')",
        "fixtureSeed=$(Get-NotNullValue $fixture 'seed')",
        "fixtureFiles=$(Get-NotNullValue $fixture 'fileCount')",
        "fixtureDirectories=$(Get-NotNullValue $fixture 'directoryCount')",
        "fixtureLogicalBytes=$(Get-NotNullValue $fixture 'totalLogicalBytes')",
        "fixtureFileSizeMinBytes=$(Get-NotNullValue $fixture 'minimumFileBytes')",
        "fixtureFileSizeMaxBytes=$(Get-NotNullValue $fixture 'maximumFileBytes')",
        "memorySampleIntervalMs=$(Get-NotNullValue $method 'memorySampleIntervalMilliseconds')",
        "maxConcurrency=$(Get-NotNullValue $method 'maxConcurrency')",
        "fullSamples=$fullCount/$(Get-NotNullValue $method 'requestedFullScanSamples')",
        "fullScanMedianMs=$(Format-InvariantNumber (Get-NotNullValue $full 'median'))",
        "fullScanMinMs=$(Format-InvariantNumber (Get-NotNullValue $full 'min'))",
        "fullScanMaxMs=$(Format-InvariantNumber (Get-NotNullValue $full 'max'))",
        "fullPeakPrivateMemoryMedianBytes=$(Get-NotNullValue $fullPeak 'median')",
        "fullPeakPrivateMemoryMedianMiB=$(Format-InvariantNumber $fullPeakMedianMiB)",
        "cancellationSamples=$cancelCount/$(Get-NotNullValue $method 'requestedCancellationSamples')",
        "cancellationLatencyMedianMs=$(Format-InvariantNumber (Get-NotNullValue $cancel 'median'))",
        "cancellationLatencyMinMs=$(Format-InvariantNumber (Get-NotNullValue $cancel 'min'))",
        "cancellationLatencyMaxMs=$(Format-InvariantNumber (Get-NotNullValue $cancel 'max'))",
        "cancellationPeakPrivateMemoryMedianBytes=$(Get-NotNullValue $cancelPeak 'median')",
        "documentedTargetConfiguration=$(Get-NotNullValue $observations 'runnerIsDocumentedTargetConfiguration')",
        "fixtureCleanupVerified=$(Get-NotNullValue $parsedReport 'fixtureCleanupVerified')",
        "cleanupResult=$cleanupResult",
        "samplesDetail=$sampleDetails"
    )
    $notice = Protect-ScanMeasurementText -Text ($noticeParts -join '; ')
    Write-Output "::notice title=Folder-scan measurement summary::$notice"
}

if ($failure) {
    $safeFailure = Protect-ScanMeasurementText -Text $failure
    if ($safeFailure -match '[A-Za-z]:\\|\\\\|/') {
        $safeFailure = 'Folder-scan measurement failed; see the uploaded results and CI stage.'
    }
    Write-Output "::error title=Folder-scan measurement failed::$safeFailure"
    throw $safeFailure
}

Write-Output '::notice title=Folder-scan measurement completed::Measurement passed its validity checks. Values are service-level informational observations, not packaged-app GUI performance.'
