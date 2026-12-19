param(
    [string]$InstallDir = ""
)

$ErrorActionPreference = 'Stop'

# Pinned official Inno Setup 7.1.1 x64 release asset from the immutable
# jrsoftware/issrc GitHub release. Verify the published SHA-256 and the
# Authenticode signature before running the installer. Keep TLS certificate
# validation enabled; never disable it to work around a download failure.
$downloadUri = 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
$expectedSha256 = '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'
$expectedSignerCommonName = 'Pyrsys B.V.'

if (-not $downloadUri.StartsWith('https://', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Inno Setup download URI must use HTTPS."
}

if (-not $InstallDir) {
    $InstallDir = Join-Path $env:RUNNER_TEMP 'inno-setup-7.1.1'
}
$installRoot = (New-Item -ItemType Directory -Force -Path (Join-Path $env:RUNNER_TEMP 'inno-setup-download')).FullName
$downloadPath = Join-Path $installRoot 'innosetup-7.1.1-x64.exe'

if ($PSVersionTable.PSVersion.Major -lt 6) {
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12
}

Write-Host "Downloading pinned Inno Setup 7.1.1 from $downloadUri"
Invoke-WebRequest -Uri $downloadUri -OutFile $downloadPath -UseBasicParsing

$actualSha256 = (Get-FileHash -LiteralPath $downloadPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualSha256 -ne $expectedSha256) {
    throw "Inno Setup SHA-256 mismatch. Expected $expectedSha256, got $actualSha256."
}

$signature = Get-AuthenticodeSignature -LiteralPath $downloadPath
if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate) {
    throw "Inno Setup Authenticode signature is not valid: $($signature.Status)"
}
$signerName = $signature.SignerCertificate.GetNameInfo(
    [System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName,
    $false)
if ($signerName -ne $expectedSignerCommonName) {
    throw "Inno Setup signer certificate common name is '$signerName', expected '$expectedSignerCommonName'."
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
$startInfo = [System.Diagnostics.ProcessStartInfo]::new()
$startInfo.FileName = $downloadPath
$startInfo.UseShellExecute = $false
foreach ($argument in @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', "/DIR=$InstallDir")) {
    $startInfo.ArgumentList.Add($argument)
}
$process = [System.Diagnostics.Process]::Start($startInfo)
$process.WaitForExit()
if ($process.ExitCode -ne 0) {
    throw "Inno Setup installation failed with exit code $($process.ExitCode)."
}

$isccPath = Join-Path $InstallDir 'ISCC.exe'
if (-not (Test-Path -LiteralPath $isccPath)) {
    throw "ISCC.exe was not found after Inno Setup installation: $isccPath"
}

Write-Output "ISCC=$isccPath"
