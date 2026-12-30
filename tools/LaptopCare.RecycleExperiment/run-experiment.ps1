# Disposable GitHub Actions runner only. Creates a temporary VHD so that Recycle Bin
# settings are changed for that volume and never for a volume holding anything else.
param([Parameter(Mandatory)] [string] $Tool)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Run only on a disposable GitHub Actions runner.' }

$vhd = Join-Path $env:RUNNER_TEMP 'recycle-experiment.vhdx'
$letter = 'R'
if (Test-Path "${letter}:\") { throw "Drive ${letter}: is already in use." }
@"
create vdisk file="$vhd" maximum=256 type=expandable
attach vdisk
create partition primary
format fs=ntfs quick label=EXPERIMENT
assign letter=$letter
"@ | Set-Content -Encoding ascii "$env:RUNNER_TEMP\diskpart.txt"
diskpart /s "$env:RUNNER_TEMP\diskpart.txt" | Write-Host
if ($LASTEXITCODE -ne 0 -or -not (Test-Path "${letter}:\")) { throw 'Could not create the disposable volume.' }

$root = "${letter}:\"
$work = New-Item -ItemType Directory -Path "${root}work"
New-SmbShare -Name experiment -Path $work.FullName -FullAccess "$env:USERDOMAIN\$env:USERNAME" | Out-Null

$volume = (mountvol $root /L).Trim()
if ($volume -notmatch '\{[0-9a-fA-F-]+\}') { throw "Unexpected volume name: $volume" }
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\$($Matches[0])"
New-Item -Path $key -Force | Out-Null

$scenarios = @(
    @{ Name = 'normal file';          Nuke = 0; MaxMB = 100; Size = 4096;    Directory = $work.FullName }
    @{ Name = 'larger than the bin';  Nuke = 0; MaxMB = 1;   Size = 5242880; Directory = $work.FullName }
    @{ Name = 'bin turned off';       Nuke = 1; MaxMB = 100; Size = 4096;    Directory = $work.FullName }
    @{ Name = 'network share';        Nuke = 0; MaxMB = 100; Size = 4096;    Directory = '\\localhost\experiment' }
)

$rows = foreach ($scenario in $scenarios) {
    Set-ItemProperty -Path $key -Name NukeOnDelete -Type DWord -Value $scenario.Nuke
    Set-ItemProperty -Path $key -Name MaxCapacity -Type DWord -Value $scenario.MaxMB
    foreach ($mode in 'observe', 'veto', 'veto-unless-recycle', 'nuke-warning') {
        $output = & dotnet $Tool $scenario.Directory $mode $scenario.Size $root
        if ($LASTEXITCODE -ne 0) { throw "Trial failed: $($scenario.Name) / $mode" }
        $trial = $output | Select-Object -Last 1 | ConvertFrom-Json
        $trial | Add-Member -NotePropertyName scenario -NotePropertyValue $scenario.Name -PassThru
    }
}

$report = New-Item -ItemType Directory -Force -Path 'artifacts/recycle-experiment'
$rows | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $report 'results.json')

$system = "$([System.Runtime.InteropServices.RuntimeInformation]::OSDescription) ($env:ImageOS $env:ImageVersion)"
$lines = @($system) + @($rows | ForEach-Object {
    "$($_.scenario) | $($_.mode) | $($_.fate) | pre=$($_.preFlags) | post=$($_.postFlags) | hr=$($_.deleteResult) | new=$($_.newItem) | perform=$($_.performResult) | aborted=$($_.aborted) | finished=$($_.finished) $($_.error)"
})
$lines | Write-Host
# One annotation carries every row, so the results can be read through the API.
Write-Host "::notice title=Recycle experiment::$($lines -join '%0A')"
