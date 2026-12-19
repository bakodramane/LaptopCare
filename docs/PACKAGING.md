# Portable package contents and build provenance (Phase 6 distribution)

This increment extends the existing self-contained `win-x64` portable ZIP workflow. It adds verified package contents, a machine-readable manifest, SHA-256 checksums and supplied runtime notices. It does not publish a release, create a tag, build an installer or add code signing.

## Build workflow

The CI Windows job and a local Windows or Linux checkout use the same commands:

```powershell
dotnet restore
dotnet build --configuration Release --no-restore
dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o artifacts/portable

$sdk = (dotnet --version).Trim()
$version = (dotnet msbuild src/LaptopCare.Desktop/LaptopCare.Desktop.csproj -getProperty:Version).Trim()
$commit = (git rev-parse HEAD).Trim()
$nugetPackages = ((dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', '').Trim()

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release -- package `
  --publish-dir "artifacts/portable" `
  --repo-root "." `
  --output-dir "artifacts" `
  --stage-dir "artifacts/portable-package" `
  --nuget-packages "$nugetPackages" `
  --version "$version" `
  --commit "$commit" `
  --rid "win-x64" `
  --configuration "Release" `
  --sdk-version "$sdk"

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release -- verify-zip `
  --zip "artifacts/LaptopCare-win-x64-portable.zip" `
  --checksum-file "artifacts/LaptopCare-win-x64-portable.zip.sha256"
```

The `package` command builds `artifacts/portable-package`, writes the metadata files, verifies the staged directory, creates the ZIP and verifies the ZIP from a fresh temporary extraction. The CI workflow then runs `verify-zip` again as a separate step before uploading the artefact.

## Generated artefact names

| Artefact | Location | Purpose |
|---|---|---|
| `LaptopCare-win-x64-portable.zip` | `artifacts/` and CI artefact `laptopcare-win-x64-portable` | Self-contained `win-x64` portable package |
| `LaptopCare-win-x64-portable.zip.sha256` | `artifacts/` and CI artefact `laptopcare-win-x64-portable` | Separate SHA-256 checksum of the final ZIP |
| `package-manifest.json` | Inside the ZIP | Machine-readable build provenance |
| `SHA256SUMS.txt` | Inside the ZIP | Per-file SHA-256 checksums of the package payload and packaged documentation/licence files |

The CI artefact retention is 14 days. It is a development build artefact, not a release.

## Package contents

The ZIP root contains:

- `LaptopCare.exe` and the self-contained runtime files required to run the app without a separate .NET installation.
- `fr/*.resources.dll`, including `fr/LaptopCare.Core.resources.dll` for French resources.
- `LICENSE.txt`, a copy of the project MIT licence.
- `THIRD-PARTY-NOTICES.txt`, containing the supplied licence and notice texts for the bundled .NET runtime.
- `PORTABLE-README.txt`, a concise user-facing README for extracting, running and verifying the package.
- `package-manifest.json`, the build provenance manifest.
- `SHA256SUMS.txt`, the per-file SHA-256 list.

The payload policy is a filename allowlist, applied identically during packaging, directory verification and ZIP verification:

- Root-level `.json` files: only `LaptopCare.deps.json` and `LaptopCare.runtimeconfig.json`. Other root-level JSON files, including `credentials.json`, `secrets.json`, environment dumps and any innocuous unexpected JSON file, are rejected even if their checksum is valid and listed in `SHA256SUMS.txt`.
- Root-level executable files: only `LaptopCare.exe` and `createdump.exe` (the runtime crash-dump helper). Other executable names are rejected.
- French resources: only the explicit `fr/*.resources.dll` names in `AllowedFrenchResourceFiles` in `tools/LaptopCare.PackageTool/PortablePackage.cs` (the bundled WPF resources and `fr/LaptopCare.Core.resources.dll`). Other `fr` resource names are rejected.
- Root-level `.dll` files: allowed for the self-contained .NET runtime and LaptopCare application assemblies. This is an extension allowance, not a content scan or a check against `LaptopCare.deps.json`; a stray or renamed `.dll` in the publish output would be accepted.
- Named metadata files: `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`, `PORTABLE-README.txt`, `package-manifest.json` and `SHA256SUMS.txt`. Package verification skips the allowlist for these exact names because they are required package metadata; a publish-output file with one of those names is rejected because it is not an allowed published file.

Debug symbols are not published (`DebugType=None`, `DebugSymbols=false`). Hidden files or directories, nested directories other than the listed `fr` resources, debug symbols (`.pdb`), source and project files, solution files, test results (`.trx`), logs, caches, archives, NuGet packages, local `settings.json` and `activity.json` and other files outside the policy are rejected. Packaging fails if a publish file is not permitted, any required payload file or notice is missing, or checksum or metadata verification fails. This policy limits accidental packaging of unexpected publish files. It is not a secret scanner or a malware scanner and cannot prove that an allowed file contains no sensitive or unwanted content.

## Updating the payload allowlist

When an intentional application or runtime change adds or removes a published JSON file, executable file or French resource file, packaging fails closed with an error that names the unexpected file and, for JSON and executable files, lists the allowed names. Update the matching explicit array in `tools/LaptopCare.PackageTool/PortablePackage.cs` (`AllowedPublishJsonFiles`, `AllowedExecutableFiles`, `AllowedFrenchResourceFiles` or the required payload list), update `PortablePackageTests` fixtures and negative cases, and run the Release build, portable tests and Windows CI packaging and fresh-extraction verification before merging. Runtime updates may change the root `.dll` set; root `.dll` names are accepted without a fixed list for that reason. Do not add wildcard JSON or executable extensions to fix a failure.

## Manifest and provenance

`package-manifest.json` contains:

| Field | Meaning |
|---|---|
| `schemaVersion` | Manifest schema version (`1`) |
| `application` | `LaptopCare` |
| `version` | Application version from MSBuild (`0.1.0` in this increment) |
| `sourceCommit` | Full 40-character lowercase Git commit SHA of the build |
| `targetRid` | Target runtime identifier (`win-x64`) |
| `configuration` | Build configuration (`Release`) |
| `sdkVersion` | .NET SDK version reported by `dotnet --version` |
| `runtime` | Bundled `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` versions read from `LaptopCare.runtimeconfig.json` |
| `signingStatus` | `unsigned` |
| `buildKind` | `development-portable` |

Verification checks the manifest schema and confirms the runtime versions match `LaptopCare.runtimeconfig.json`. Packaging writes no absolute workspace or publish paths to the manifest or packaged README.

## Checksums and circular dependencies

`SHA256SUMS.txt` lists lowercase SHA-256 hashes for every package file except `SHA256SUMS.txt` and `package-manifest.json`. Those two metadata files are excluded so the manifest and checksum list do not depend on their own hashes. The separate ZIP sidecar `LaptopCare-win-x64-portable.zip.sha256` covers the complete ZIP, including those metadata files.

Verification from a fresh extraction checks:

- the ZIP sidecar hash and archive name;
- the presence of the required executable, runtime files, French resources, licence, notices, README, manifest and checksum file;
- that every payload file matches the explicit allowlist (JSON, executable, French resource and root `.dll` rules) and no forbidden or unexpected file is present;
- the manifest fields and runtime versions;
- that the checksum list contains no duplicates, missing files or unlisted payload files;
- that every listed payload file matches its SHA-256 hash.

The packaging tool uses the standard .NET SHA-256 implementation and ZIP extraction. On Windows, users can also verify the ZIP with `Get-FileHash .\LaptopCare-win-x64-portable.zip -Algorithm SHA256` and verify extracted files with the PowerShell loop or `sha256sum -c SHA256SUMS.txt` commands in `PORTABLE-README.txt`.

## Licence and third-party notices

The LaptopCare application projects have no NuGet runtime dependencies; xUnit and `Microsoft.NET.Test.Sdk` packages are test-only and are not distributed in the package. The self-contained package bundles the .NET runtime and Windows Desktop runtime restored for the build.

`THIRD-PARTY-NOTICES.txt` is assembled at package time from the licence and notice files supplied in the restored runtime packages:

- `Microsoft.NETCore.App.Runtime.win-x64`: `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`;
- `Microsoft.WindowsDesktop.App.Runtime.win-x64`: `LICENSE`.

Packaging fails if a supplied notice file is missing. The texts are copied verbatim with a short factual header that identifies the bundled runtime versions and states that the file is not a complete legal audit of every bundled binary. No licence or notice text is invented. This increment does not produce a full legal audit of every transitive component or a complete SBOM; those remain distribution limitations.

## Signing status

The package is an **unsigned development build**. No code signing certificate is configured or used. Checksums verify integrity only: they do not establish publisher identity, do not prove who built the package, do not imply code signing or Windows SmartScreen acceptance and do not mean that Windows or an organisation accepts the build. No public release or Git tag is created.

## Runtime security updates

This is a self-contained build: it bundles .NET and therefore does not use a machine-wide .NET installation that Windows Update or a service can patch separately. The bundled runtime files do not update themselves. To receive .NET runtime security updates, users must obtain a package rebuilt with an updated .NET runtime. LaptopCare has no auto-updater. This responsibility is stated in `PORTABLE-README.txt` and in the README.

## Local validation

On Linux with .NET SDK 10.0.405:

- Release build passed with 0 warnings and 0 errors.
- Portable tests passed: 272 passed, 0 failed, 0 skipped. This includes the original `PortablePackageTests` for successful packaging and verification, missing required files, tampered payloads, tampered checksum files and sidecars, invalid manifest fields, missing runtime notices and forbidden development files, plus new negative cases for `credentials.json`, `secrets.json`, `environment-dump.json` and `unexpected.json` in publish output, extracted packages with valid checksum entries and a rebuilt ZIP with valid checksum and sidecar. Unexpected executables and French-resource names are also rejected.
- Local `dotnet publish` followed by `package` and `verify-zip` passed with the stricter policy. The local package contained 262 payload files and 264 total files, no `.pdb` files and the required French resource `fr/LaptopCare.Core.resources.dll`.
- Windows CI run `50494480309` (run #105) on commit `e24dc7694e91cd246cfe4f4480b7063ed0cb8d34` completed successfully on Linux and Windows with the stricter policy. The Windows job ran the actual Windows publish, package creation, separate fresh-extraction `verify-zip` step and upload of CI artefact `laptopcare-win-x64-portable` (ZIP plus sidecar; 62,058,823 bytes; artefact id `17312626243`; API digest `sha256:4d41c00f0eec857022812c6f3195296909b048365cc41e18a0ac47284a311492`). Windows tests run in CI; WPF tests and the Windows launcher cannot run on Linux.

Successful extraction and hash verification do not prove that the GUI starts or works. Clean Windows launch checks remain manual and are recorded in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) as checks 80–83 and remain **blocked/unrun** until performed on a disposable Windows 11 x64 VM.
