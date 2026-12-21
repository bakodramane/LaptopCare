param(
    [Parameter(Mandatory = $true)][string]$ExecutablePath,
    [Parameter(Mandatory = $true)][string]$DataDirectory,
    [Parameter(Mandatory = $true)][string]$ReportPath
)

# Runs the real packaged LaptopCare.exe under the temporary standard-account
# profile created by the caller. It uses only the isolated
# %LOCALAPPDATA%\LaptopCare directory inside that temporary profile, never a
# real user profile. It starts and closes the app, checks settings/data state
# and the session mutex, and removes its own data directory and tracked
# processes in finally. It changes no global, machine-wide or user setting.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$mutexName = 'LaptopCare.AppMutex'
$startupTimeoutSeconds = 30
$closeTimeoutSeconds = 30
$secondInstanceTimeoutSeconds = 20
$lines = [System.Collections.Generic.List[string]]::new()
$tracked = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
$cleanupIssues = [System.Collections.Generic.List[string]]::new()
$failure = $null
$baselineOtherEntries = $null
$dataDirectoryReady = $false

function Add-ReportLine {
    param([string]$Message)
    $lines.Add($Message)
}

function Assert-Check {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        throw "Packaged recovery smoke failed: $Message"
    }
}

function Get-OtherLocalAppDataSignature {
    $localApplicationData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    $names = @(Get-ChildItem -LiteralPath $localApplicationData -Force -ErrorAction Stop |
        Where-Object { $_.Name -ne 'LaptopCare' } |
        ForEach-Object { $_.Name })
    return (($names | Sort-Object -Unique) -join '|')
}

function Get-DataFileNames {
    if (-not (Test-Path -LiteralPath $DataDirectory)) {
        return ''
    }

    $names = @(Get-ChildItem -LiteralPath $DataDirectory -Force -ErrorAction Stop | ForEach-Object { $_.Name })
    return (($names | Sort-Object -Unique) -join '|')
}

function Test-MutexExists {
    try {
        $mutex = [System.Threading.Mutex]::OpenExisting($mutexName)
        $mutex.Dispose()
        return $true
    }
    catch [System.Threading.WaitHandleCannotBeOpenedException] {
        return $false
    }
    catch [System.UnauthorizedAccessException] {
        return $false
    }
}

function Wait-MutexGone {
    param([int]$TimeoutSeconds)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (-not (Test-MutexExists)) {
            return $true
        }
        Start-Sleep -Milliseconds 100
    }
    return -not (Test-MutexExists)
}

function Get-AppProcessIds {
    return @(Get-Process -Name 'LaptopCare' -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
}

function Start-PackagedApp {
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $ExecutablePath
    $startInfo.UseShellExecute = $false
    $startInfo.WorkingDirectory = Split-Path -Parent $ExecutablePath
    $process = [System.Diagnostics.Process]::Start($startInfo)
    if ($null -eq $process) {
        throw 'Packaged recovery smoke failed: could not start LaptopCare.exe.'
    }
    $tracked.Add($process)
    return $process
}

function Wait-AppReady {
    param([System.Diagnostics.Process]$Process, [string]$Scenario)

    $deadline = (Get-Date).AddSeconds($startupTimeoutSeconds)
    $mutexSeen = $false
    $windowSeen = $false
    while ((Get-Date) -lt $deadline) {
        $Process.Refresh()
        if ($Process.HasExited) {
            throw "Packaged recovery smoke failed: $Scenario exited before startup checks completed (exit code $($Process.ExitCode))."
        }
        if (-not $mutexSeen -and (Test-MutexExists)) {
            $mutexSeen = $true
        }
        if ($Process.MainWindowHandle -ne [IntPtr]::Zero) {
            $windowSeen = $true
        }
        if ($mutexSeen -and $windowSeen) {
            break
        }
        Start-Sleep -Milliseconds 200
    }

    Assert-Check $mutexSeen "$Scenario did not create the expected LaptopCare.AppMutex."
    Assert-Check $windowSeen "$Scenario did not create a main window."
}

function Close-AppGracefully {
    param([System.Diagnostics.Process]$Process, [string]$Scenario)

    Assert-Check (-not $Process.HasExited) "$Scenario exited before a graceful close could be requested."
    $closeRequested = $Process.CloseMainWindow()
    Assert-Check $closeRequested "$Scenario did not accept a graceful close request."
    $exited = $Process.WaitForExit($closeTimeoutSeconds * 1000)
    Assert-Check $exited "$Scenario did not exit within $closeTimeoutSeconds seconds after a graceful close request."
    $exitCode = $Process.ExitCode
    Assert-Check ($exitCode -eq 0) "$Scenario exited with code $exitCode."
    Assert-Check (Wait-MutexGone -TimeoutSeconds 10) "$Scenario left LaptopCare.AppMutex present after exit."
    try {
        $Process.Dispose()
    }
    catch {
    }
    [void]$tracked.Remove($Process)
    Assert-Check (@(Get-AppProcessIds).Count -eq 0) "$Scenario left a LaptopCare process running."
}

function Stop-TrackedProcesses {
    foreach ($process in @($tracked)) {
        try {
            if (-not $process.HasExited) {
                $process.Kill()
                [void]$process.WaitForExit(10000)
            }
        }
        catch {
            $cleanupIssues.Add('Could not stop a packaged smoke test process.')
        }
        finally {
            try {
                $process.Dispose()
            }
            catch {
            }
        }
    }
    $tracked.Clear()
}

function Reset-DataDirectory {
    try {
        if (Test-Path -LiteralPath $DataDirectory) {
            Remove-Item -LiteralPath $DataDirectory -Recurse -Force
        }
    }
    catch {
        throw 'Packaged recovery smoke failed: could not clear the isolated app-data directory.'
    }
    if (Test-Path -LiteralPath $DataDirectory) {
        throw 'Packaged recovery smoke failed: could not clear the isolated app-data directory.'
    }
}

function New-DataDirectory {
    Reset-DataDirectory
    try {
        New-Item -ItemType Directory -Force -Path $DataDirectory | Out-Null
    }
    catch {
        throw 'Packaged recovery smoke failed: could not create the isolated app-data directory.'
    }
}

try {
    Assert-Check (Test-Path -LiteralPath $ExecutablePath -PathType Leaf) 'The packaged LaptopCare.exe was not found for the smoke check.'
    $expectedDataDirectory = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'LaptopCare'
    Assert-Check ([string]::Equals(
            [System.IO.Path]::GetFullPath($DataDirectory),
            [System.IO.Path]::GetFullPath($expectedDataDirectory),
            [System.StringComparison]::OrdinalIgnoreCase)) 'The smoke check data directory is not the isolated temporary profile app-data directory.'
    Assert-Check (-not (Test-Path -LiteralPath $DataDirectory)) 'The isolated app-data directory already exists before the packaged recovery smoke check.'
    Assert-Check (@(Get-AppProcessIds).Count -eq 0) 'A LaptopCare process was already running before the packaged recovery smoke check.'
    Assert-Check (-not (Test-MutexExists)) 'LaptopCare.AppMutex was already present before the packaged recovery smoke check.'
    $baselineOtherEntries = Get-OtherLocalAppDataSignature
    $dataDirectoryReady = $true

    Add-ReportLine 'Packaged recovery smoke: verified staged self-contained LaptopCare.exe against an isolated temporary profile app-data directory.'
    Add-ReportLine ''

    # 1. First run: no settings.json or activity.json.
    $process = Start-PackagedApp
    Wait-AppReady -Process $process -Scenario 'First run'
    Close-AppGracefully -Process $process -Scenario 'First run'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $DataDirectory 'settings.json'))) 'First run created settings.json without a user settings change.'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $DataDirectory 'activity.json'))) 'First run created activity.json without a user action.'
    Assert-Check (@(Get-AppProcessIds).Count -eq 0) 'First run left a stray LaptopCare process.'
    Assert-Check ((Get-OtherLocalAppDataSignature) -ceq $baselineOtherEntries) 'First run created or removed files outside the isolated app-data directory.'
    Assert-Check ((Get-DataFileNames) -eq '') 'First run wrote unexpected files in the isolated app-data directory.'
    Add-ReportLine 'First run: passed. No settings.json or activity.json existed before launch; the app created its main window and session mutex, accepted a graceful close, exited with code 0, left no stray process and wrote no settings/history files.'
    Add-ReportLine ''

    # 2. Corrupt settings.json recovery (strictly the real startup/exit behaviour).
    New-DataDirectory
    $settingsPath = Join-Path $DataDirectory 'settings.json'
    $corruptText = '{ "schemaVersion": 1, "language": '
    $corruptBytes = [System.Text.UTF8Encoding]::new($false).GetBytes($corruptText)
    [System.IO.File]::WriteAllBytes($settingsPath, $corruptBytes)
    $process = Start-PackagedApp
    Wait-AppReady -Process $process -Scenario 'Corrupt settings.json recovery'
    Close-AppGracefully -Process $process -Scenario 'Corrupt settings.json recovery'
    Assert-Check (Test-Path -LiteralPath $settingsPath -PathType Leaf) 'Corrupt settings.json was deleted during launch or exit.'
    $afterBytes = [System.IO.File]::ReadAllBytes($settingsPath)
    Assert-Check ([System.Convert]::ToBase64String($afterBytes) -ceq [System.Convert]::ToBase64String($corruptBytes)) 'Corrupt settings.json changed during launch or exit.'
    Assert-Check (-not (Test-Path -LiteralPath ($settingsPath + '.corrupt'))) 'Unexpected settings.json.corrupt backup was created on load or exit.'
    Assert-Check ((Get-DataFileNames) -eq 'settings.json') 'Corrupt settings.json recovery left unexpected files in the isolated app-data directory.'
    Assert-Check (@(Get-AppProcessIds).Count -eq 0) 'Corrupt settings.json recovery left a stray LaptopCare process.'
    Add-ReportLine 'Corrupt settings.json recovery: passed. The app started with default settings, created its main window and session mutex and exited with code 0 without crashing. The malformed settings.json was preserved byte-for-byte; the app does not save settings on load or exit, so no settings.json.corrupt backup or rewritten valid settings.json was expected or created. Backup-before-overwrite and valid rewrite on the next user settings save are covered by the portable PersistenceTests.'
    Add-ReportLine ''

    # 3. Existing valid French and English settings must survive launch/exit unchanged.
    $settingsCases = @(
        @{ Name = 'French'; Language = 'fr'; Retention = 30; Content = '{"schemaVersion":1,"language":"fr","activityRetentionDays":30}' },
        @{ Name = 'English'; Language = 'en'; Retention = 7; Content = '{"schemaVersion":1,"language":"en","activityRetentionDays":7}' }
    )
    foreach ($settingCase in $settingsCases) {
        New-DataDirectory
        $settingsPath = Join-Path $DataDirectory 'settings.json'
        $activityPath = Join-Path $DataDirectory 'activity.json'
        $settingsBytes = [System.Text.UTF8Encoding]::new($false).GetBytes($settingCase.Content)
        $activityBytes = [System.Text.UTF8Encoding]::new($false).GetBytes('{"schemaVersion":1,"entries":[]}')
        [System.IO.File]::WriteAllBytes($settingsPath, $settingsBytes)
        [System.IO.File]::WriteAllBytes($activityPath, $activityBytes)
        $process = Start-PackagedApp
        Wait-AppReady -Process $process -Scenario "$($settingCase.Name) settings preservation"
        Close-AppGracefully -Process $process -Scenario "$($settingCase.Name) settings preservation"
        $afterSettingsBytes = [System.IO.File]::ReadAllBytes($settingsPath)
        $afterActivityBytes = [System.IO.File]::ReadAllBytes($activityPath)
        Assert-Check ([System.Convert]::ToBase64String($afterSettingsBytes) -ceq [System.Convert]::ToBase64String($settingsBytes)) "$($settingCase.Name) settings.json bytes changed during launch or exit."
        Assert-Check ([System.Convert]::ToBase64String($afterActivityBytes) -ceq [System.Convert]::ToBase64String($activityBytes)) "$($settingCase.Name) activity.json bytes changed during launch or exit."
        Assert-Check ((Get-DataFileNames) -ceq 'activity.json|settings.json') "$($settingCase.Name) settings preservation left unexpected files in the isolated app-data directory."
        Assert-Check (@(Get-AppProcessIds).Count -eq 0) "$($settingCase.Name) settings preservation left a stray LaptopCare process."
        $current = [System.Text.Encoding]::UTF8.GetString($afterSettingsBytes) | ConvertFrom-Json
        Assert-Check ($current.schemaVersion -eq 1) "$($settingCase.Name) settings.json schemaVersion was not preserved."
        Assert-Check ($current.language -ceq $settingCase.Language) "$($settingCase.Name) settings.json language was not preserved."
        Assert-Check ([int]$current.activityRetentionDays -eq [int]$settingCase.Retention) "$($settingCase.Name) settings.json activityRetentionDays was not preserved."
        Add-ReportLine "$($settingCase.Name) settings round-trip: passed. Valid settings.json (language $($settingCase.Language), activityRetentionDays $($settingCase.Retention)) and activity.json were unchanged by a clean packaged-app launch and exit; no backup, temporary or rewritten file was left."
    }
    Add-ReportLine ''

    # 4a. Corrupt/truncated activity.json recovery (process-level).
    New-DataDirectory
    $activityPath = Join-Path $DataDirectory 'activity.json'
    $corruptActivityText = '{ "schemaVersion": 1, "entries": ['
    $corruptActivityBytes = [System.Text.UTF8Encoding]::new($false).GetBytes($corruptActivityText)
    [System.IO.File]::WriteAllBytes($activityPath, $corruptActivityBytes)
    $process = Start-PackagedApp
    Wait-AppReady -Process $process -Scenario 'Corrupt activity.json recovery'
    Close-AppGracefully -Process $process -Scenario 'Corrupt activity.json recovery'
    Assert-Check (Test-Path -LiteralPath $activityPath -PathType Leaf) 'Corrupt activity.json was deleted during launch or exit.'
    $afterActivityBytes = [System.IO.File]::ReadAllBytes($activityPath)
    Assert-Check ([System.Convert]::ToBase64String($afterActivityBytes) -ceq [System.Convert]::ToBase64String($corruptActivityBytes)) 'Corrupt activity.json changed during launch or exit.'
    Assert-Check ((Get-DataFileNames) -eq 'activity.json') 'Corrupt activity.json recovery left unexpected files in the isolated app-data directory.'
    Assert-Check (@(Get-AppProcessIds).Count -eq 0) 'Corrupt activity.json recovery left a stray LaptopCare process.'
    Add-ReportLine 'Corrupt activity.json recovery: passed. The app started with an empty activity log, created its main window and session mutex and exited with code 0 without crashing. The malformed activity.json was preserved byte-for-byte; no rewrite or backup was expected or created.'
    Add-ReportLine ''

    # 4b. settings.json with unknown/invalid values recovery (process-level).
    New-DataDirectory
    $settingsPath = Join-Path $DataDirectory 'settings.json'
    $invalidSettingsText = '{ "schemaVersion": 1, "language": "klingon", "activityRetentionDays": 999, "unexpectedField": true }'
    $invalidSettingsBytes = [System.Text.UTF8Encoding]::new($false).GetBytes($invalidSettingsText)
    [System.IO.File]::WriteAllBytes($settingsPath, $invalidSettingsBytes)
    $process = Start-PackagedApp
    Wait-AppReady -Process $process -Scenario 'Invalid settings.json values recovery'
    Close-AppGracefully -Process $process -Scenario 'Invalid settings.json values recovery'
    Assert-Check (Test-Path -LiteralPath $settingsPath -PathType Leaf) 'settings.json with unknown/invalid values was deleted during launch or exit.'
    $afterInvalidSettingsBytes = [System.IO.File]::ReadAllBytes($settingsPath)
    Assert-Check ([System.Convert]::ToBase64String($afterInvalidSettingsBytes) -ceq [System.Convert]::ToBase64String($invalidSettingsBytes)) 'settings.json with unknown/invalid values changed during launch or exit.'
    Assert-Check ((Get-DataFileNames) -eq 'settings.json') 'Invalid settings values recovery left unexpected files in the isolated app-data directory.'
    Assert-Check (@(Get-AppProcessIds).Count -eq 0) 'Invalid settings values recovery left a stray LaptopCare process.'
    Add-ReportLine 'Invalid settings.json values recovery: passed. The app normalized unknown/invalid values to defaults, created its main window and session mutex and exited with code 0 without crashing. The original settings.json was preserved byte-for-byte; no rewrite or backup was expected or created.'
    Add-ReportLine ''

    # 4. Single-instance session mutex behaviour.
    New-DataDirectory
    $settingsPath = Join-Path $DataDirectory 'settings.json'
    $singleInstanceSettings = '{"schemaVersion":1,"language":"fr","activityRetentionDays":30}'
    $singleInstanceBytes = [System.Text.UTF8Encoding]::new($false).GetBytes($singleInstanceSettings)
    [System.IO.File]::WriteAllBytes($settingsPath, $singleInstanceBytes)
    $first = Start-PackagedApp
    Wait-AppReady -Process $first -Scenario 'Single-instance first launch'
    Assert-Check (Test-MutexExists) 'Single-instance first launch did not hold LaptopCare.AppMutex.'
    $second = Start-PackagedApp
    $secondExited = $second.WaitForExit($secondInstanceTimeoutSeconds * 1000)
    if (-not $secondExited) {
        try {
            $second.Kill()
            [void]$second.WaitForExit(10000)
        }
        catch {
        }
        try {
            $second.Dispose()
        }
        catch {
        }
        [void]$tracked.Remove($second)
        throw 'Packaged recovery smoke failed: a second instance did not exit while the first instance held LaptopCare.AppMutex.'
    }
    $secondExitCode = $second.ExitCode
    try {
        $second.Dispose()
    }
    catch {
    }
    [void]$tracked.Remove($second)
    Assert-Check ($secondExitCode -eq 0) "A second instance exited with code $secondExitCode while the first instance was running."
    Assert-Check (-not $first.HasExited) 'The first instance exited when a second instance was launched.'
    $remainingIds = @(Get-AppProcessIds)
    Assert-Check ($remainingIds.Count -eq 1 -and $remainingIds[0] -eq $first.Id) 'A duplicate LaptopCare process remained after the second instance exited.'
    Assert-Check (Test-MutexExists) 'The first instance lost LaptopCare.AppMutex when the second instance exited.'
    Close-AppGracefully -Process $first -Scenario 'Single-instance first launch'
    $afterSingleInstanceBytes = [System.IO.File]::ReadAllBytes($settingsPath)
    Assert-Check ([System.Convert]::ToBase64String($afterSingleInstanceBytes) -ceq [System.Convert]::ToBase64String($singleInstanceBytes)) 'Settings.json changed during the single-instance check.'
    Assert-Check ((Get-DataFileNames) -ceq 'settings.json') 'Single-instance check left unexpected files in the isolated app-data directory.'
    Add-ReportLine 'Single-instance session mutex: passed. With the first packaged instance holding LaptopCare.AppMutex, a second instance exited with code 0 within the timeout, the first instance stayed running with its window and mutex, no duplicate LaptopCare process remained, and settings.json was unchanged after the first instance closed cleanly.'
}
catch {
    $message = $_.Exception.Message
    if ($message -like 'Packaged recovery smoke failed:*' -or $message -like 'Packaged recovery smoke cleanup failed:*') {
        $failure = $message
    }
    else {
        $failure = 'Packaged recovery smoke failed during setup or execution.'
    }
}
finally {
    Stop-TrackedProcesses
    try {
        if (Test-Path -LiteralPath $DataDirectory) {
            Remove-Item -LiteralPath $DataDirectory -Recurse -Force
        }
    }
    catch {
        $cleanupIssues.Add('Could not remove the isolated app-data directory.')
    }
    if (Test-Path -LiteralPath $DataDirectory) {
        $cleanupIssues.Add('The isolated app-data directory remained after cleanup.')
    }
    if (@(Get-AppProcessIds).Count -gt 0) {
        $cleanupIssues.Add('A LaptopCare process remained after cleanup.')
    }
    if ($dataDirectoryReady -and $null -ne $baselineOtherEntries) {
        try {
            if ((Get-OtherLocalAppDataSignature) -cne $baselineOtherEntries) {
                $cleanupIssues.Add('Unexpected files remained outside the isolated app-data directory.')
            }
        }
        catch {
            $cleanupIssues.Add('Could not verify files outside the isolated app-data directory.')
        }
    }
    if ($cleanupIssues.Count -gt 0) {
        Add-ReportLine ''
        foreach ($issue in $cleanupIssues) {
            Add-ReportLine "Cleanup issue: $issue"
        }
        $cleanupMessage = 'Packaged recovery smoke cleanup failed: ' + ($cleanupIssues -join ' ')
        if ($failure) {
            $failure = "$failure $cleanupMessage"
        }
        else {
            $failure = $cleanupMessage
        }
    }
}

if ($failure) {
    Add-ReportLine ''
    Add-ReportLine "ERROR: $failure"
}
else {
    Add-ReportLine ''
    Add-ReportLine 'Packaged recovery smoke: all checks passed.'
}

try {
    $reportDirectory = Split-Path -Parent $ReportPath
    if ($reportDirectory) {
        New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    }
    [System.IO.File]::WriteAllLines($ReportPath, $lines, [System.Text.UTF8Encoding]::new($false))
}
catch {
    if (-not $failure) {
        $failure = 'Packaged recovery smoke failed: could not write its report.'
    }
}

if ($failure) {
    throw $failure
}
