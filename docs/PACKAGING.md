# Distribution packages: contents, build provenance and per-user installer (Phase 6 distribution)

This document describes the self-contained `win-x64` portable ZIP and the per-user Windows installer built from the same verified staged payload. It does not publish a release, create a tag, add code signing or use signing credentials.

## Build workflow

The CI Windows job and a local Windows or Linux checkout use the same commands up to the portable package:

```powershell
dotnet restore
dotnet build --configuration Release --no-restore
dotnet restore src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --runtime win-x64 -p:SelfContained=true --force
dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -p:DebugSymbols=false -o artifacts/portable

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
  --assets-file "src/LaptopCare.Desktop/obj/project.assets.json" `
  --version "$version" `
  --commit "$commit" `
  --rid "win-x64" `
  --configuration "Release" `
  --sdk-version "$sdk"

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release -- verify-zip `
  --zip "artifacts/LaptopCare-win-x64-portable.zip" `
  --checksum-file "artifacts/LaptopCare-win-x64-portable.zip.sha256"
```

The `package` command builds `artifacts/portable-package`, writes the metadata files including the CycloneDX 1.6 JSON SBOM, verifies the staged directory, creates the ZIP and verifies the ZIP from a fresh temporary extraction. The CI workflow then runs `verify-zip` again as a separate step before uploading the portable artefact. `--assets-file` supplies the RID-specific restored dependency metadata produced by `dotnet restore ... --runtime win-x64 -p:SelfContained=true --force`, which must run before publishing and packaging; a plain restore omits the runtime and host packs. See [SBOM.md](SBOM.md) for the SBOM scope, sources, components and limits.

The per-user installer is built on Windows from the already verified `artifacts/portable-package` directory. It does not run `dotnet publish` again and does not add or rebuild application binaries:

```powershell
./packaging/install-inno-setup.ps1 -InstallDir "$env:RUNNER_TEMP\inno-setup-7.1.1"

$manifest = Get-Content -Raw "artifacts/portable-package/package-manifest.json" | ConvertFrom-Json
$stage = (Resolve-Path "artifacts/portable-package").Path
$output = (Resolve-Path "artifacts").Path
$iscc = Join-Path $env:RUNNER_TEMP "inno-setup-7.1.1\ISCC.exe"
& $iscc /Qp "/DStageDir=$stage" "/DOutputDir=$output" "/DAppVersion=$($manifest.version)" "packaging\installer.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed." }

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release --no-build -- installer-checksum `
  --installer "artifacts/LaptopCare-win-x64-setup.exe" `
  --output-dir "artifacts"

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release --no-build -- verify-installer `
  --installer "artifacts/LaptopCare-win-x64-setup.exe" `
  --checksum-file "artifacts/LaptopCare-win-x64-setup.exe.sha256"

./packaging/test-installer.ps1 `
  -InstallerPath "artifacts/LaptopCare-win-x64-setup.exe" `
  -PackageToolProject "tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj" `
  -ReportPath "artifacts/installer-validation.txt"
```

`packaging/installer.iss` includes every file and directory from the verified stage recursively. It does not exclude, replace or generate payload files. The installer build fails if `ISCC.exe` or the staged payload is missing, and the CI checks the installer checksum and installed payload after installation, upgrade and uninstallation.

## Installer tool and build dependency

The installer is built with **Inno Setup 7.1.1 (64-bit edition)**, a maintained Windows installer compiler by Jordan Russell and Martijn Laan. Inno Setup is used only as a build tool; it is not bundled in LaptopCare. Its licence is the [Inno Setup License](https://jrsoftware.org/files/is/license.txt): free to use and redistribute with its conditions, with commercial licences requested by the authors for commercial users. LaptopCare's own code remains MIT-licensed; no Inno Setup licence key or signing credential is used or stored in the repository.

`packaging/install-inno-setup.ps1` pins and verifies the official build dependency before use:

- Official immutable GitHub release asset URL: `https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe` (HTTPS only, linked from the official Inno Setup downloads page).
- Pinned SHA-256: `8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0` (matches the GitHub release asset digest and the official verification page).
- Authenticode signature must be `Valid` with signer certificate common name `Pyrsys B.V.`, the publisher named on the official verification page.
- TLS certificate validation stays enabled. The script downloads over HTTPS and never disables certificate validation or weakens TLS to make the build work.
- The verified installer is installed only for the CI user under `%RUNNER_TEMP%\inno-setup-7.1.1` with `/CURRENTUSER`; the compiler is `ISCC.exe`.

Updating Inno Setup is a deliberate build-tool change. Update the URL, version, SHA-256 and signer verification in `packaging/install-inno-setup.ps1`, re-check the official downloads and verification pages, run the Windows CI installer checks, and update this document before merging. Do not accept an unverified download or bypass signature or hash checks.

## Generated artefact names

| Artefact | Location | Purpose |
|---|---|---|
| `LaptopCare-win-x64-portable.zip` | `artifacts/` and CI artefact `laptopcare-win-x64-portable` | Self-contained `win-x64` portable package |
| `LaptopCare-win-x64-portable.zip.sha256` | `artifacts/` and CI artefact `laptopcare-win-x64-portable` | Separate SHA-256 checksum of the final ZIP |
| `LaptopCare-win-x64-setup.exe` | `artifacts/` and CI artefact `laptopcare-win-x64-installer` | Per-user Windows installer built from the verified staged payload |
| `LaptopCare-win-x64-setup.exe.sha256` | `artifacts/` and CI artefact `laptopcare-win-x64-installer` | Separate SHA-256 checksum of the installer executable |
| `installer-validation.txt` | `artifacts/` and CI artefact `laptopcare-win-x64-installer` | Administrative-runner CI installer test log and observed privilege context (separate result, not standard-account coverage) |
| `installer-standard-account-validation.txt` | `artifacts/` and CI artefact `laptopcare-win-x64-installer` | Temporary standard-account validation log with observed privilege context, packaged recovery/single-instance smoke results and sanitised output (account name, SID, machine name and paths are not recorded) |
| `startup-idle-results.json` | `artifacts/performance/` and CI artefact `laptopcare-performance-measurements` | Machine-readable startup and idle measurement result (individual samples, summary statistics, runner resources, methodology and informational target comparisons) |
| `startup-idle-summary.txt` | `artifacts/performance/` and CI artefact `laptopcare-performance-measurements` | Concise human-readable summary of the startup and idle measurement result |
| `package-manifest.json` | Inside the ZIP and the installation | Machine-readable build provenance |
| `sbom-audit-summary.txt` | `artifacts/security/` and CI artefact `laptopcare-security-audit` | Sanitised dependency and SBOM security-audit summary (CI-only, not shipped) |
| `LaptopCare-candidate-record.md` | `artifacts/candidate/` and CI artefact `laptopcare-candidate-record` | Build identity, checksums, automated results and a blank manual-check worksheet (CI-only, not shipped) |
| `LaptopCare-win-x64.cdx.json` | Inside the ZIP and the installation | CycloneDX 1.6 JSON software bill of materials for the shipped payload |
| `SHA256SUMS.txt` | Inside the ZIP and the installation | Per-file SHA-256 checksums of the package payload, SBOM and packaged documentation/licence files |

The CI artefact retention is 14 days. These are development build artefacts, not a release.

## Package contents

The ZIP root and the installed application directory contain:

- `LaptopCare.exe` and the self-contained runtime files required to run the app without a separate .NET installation.
- `fr/*.resources.dll`, including `fr/LaptopCare.Core.resources.dll` for French resources.
- `LICENSE.txt`, a copy of the project MIT licence.
- `THIRD-PARTY-NOTICES.txt`, containing the supplied licence and notice texts for the bundled .NET runtime.
- `PORTABLE-README.txt`, a concise user-facing guide for extracting, running, installing, uninstalling and verifying the package, and for the unsigned build and bundled runtime updates.
- `package-manifest.json`, the build provenance manifest.
- `LaptopCare-win-x64.cdx.json`, the CycloneDX 1.6 JSON SBOM for the shipped payload.
- `SHA256SUMS.txt`, the per-file SHA-256 list.

The installed directory additionally contains the Inno Setup uninstaller files `unins000.exe` and `unins000.dat`. Those two exact names are accepted only by installed-payload verification and are not part of the portable ZIP or its allowlist.

The payload policy is a filename allowlist, applied identically during packaging, directory verification, ZIP verification and installed-payload verification:

- Root-level `.json` files: only `LaptopCare.deps.json` and `LaptopCare.runtimeconfig.json`. Other root-level JSON files, including `credentials.json`, `secrets.json`, environment dumps and any innocuous unexpected JSON file, are rejected even if their checksum is valid and listed in `SHA256SUMS.txt`.
- Root-level executable files: only `LaptopCare.exe` and `createdump.exe` (the runtime crash-dump helper) in the package; installed-payload verification also accepts only `unins000.exe`, and requires both `unins000.exe` and `unins000.dat`. Other executable names are rejected.
- French resources: only the explicit `fr/*.resources.dll` names in `AllowedFrenchResourceFiles` in `tools/LaptopCare.PackageTool/PortablePackage.cs` (the bundled WPF resources and `fr/LaptopCare.Core.resources.dll`). Other `fr` resource names are rejected.
- Root-level `.dll` files: allowed for the self-contained .NET runtime and LaptopCare application assemblies. This is an extension allowance, not a content scan or a check against `LaptopCare.deps.json`; a stray or renamed `.dll` in the publish output would be accepted if listed in `SHA256SUMS.txt`, and an unlisted `.dll` fails checksum coverage.
- Named metadata files: `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`, `PORTABLE-README.txt`, `package-manifest.json`, `LaptopCare-win-x64.cdx.json` and `SHA256SUMS.txt`. Package verification skips the allowlist for these exact names because they are required package metadata; a publish-output file with one of those names is rejected because it is not an allowed published file.

Debug symbols are not published (`DebugType=None`, `DebugSymbols=false`). Hidden files or directories, nested directories other than the listed `fr` resources, debug symbols (`.pdb`), source and project files, solution files, test results (`.trx`), logs, caches, archives, NuGet packages, local `settings.json` and `activity.json` and other files outside the policy are rejected. Packaging fails if a publish file is not permitted, any required payload file or notice is missing, or checksum or metadata verification fails. This policy limits accidental packaging of unexpected publish files. It is not a secret scanner or a malware scanner and cannot prove that an allowed file contains no sensitive or unwanted content.

## Updating the payload allowlist

When an intentional application or runtime change adds or removes a published JSON file, executable file or French resource file, packaging fails closed with an error that names the unexpected file and, for JSON and executable files, lists the allowed names. Update the matching explicit array in `tools/LaptopCare.PackageTool/PortablePackage.cs` (`AllowedPublishJsonFiles`, `AllowedExecutableFiles`, `AllowedFrenchResourceFiles` or the required payload list), update `PortablePackageTests` fixtures and negative cases, and run the Release build, portable tests and Windows CI packaging and fresh-extraction verification before merging. Runtime updates may change the root `.dll` set; root `.dll` names are accepted without a fixed list for that reason. Do not add wildcard JSON or executable extensions to fix a failure. Do not add uninstaller names to the portable allowlist: the two exact uninstaller names are accepted only by `VerifyInstalled`.

## Installer design and ownership

`packaging/installer.iss` defines:

- **Application identity**: fixed Inno Setup `AppId={{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}` and display name `LaptopCare`. The same identity is used for installation, upgrade/reinstallation and uninstallation, so upgrades replace the same per-user installation instead of creating a second entry.
- **Per-user installation**: `PrivilegesRequired=lowest`, no elevation override, and `DefaultDirName={autopf}\LaptopCare`, which resolves to `%LOCALAPPDATA%\Programs\LaptopCare` for a standard user. `UsePreviousAppDir=yes` reuses the previous installation directory on upgrade. The installation directory page is disabled for predictable ownership, but `/DIR="<absolute path>"` remains supported for scripted or test installs, including paths with spaces and non-ASCII characters.
- **Shortcut and uninstall entry**: one Start-menu shortcut `{userprograms}\LaptopCare.lnk` pointing to `{app}\LaptopCare.exe`, and the standard Inno current-user uninstall entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}_is1`. No desktop shortcut, launch-at-sign-in entry, service, scheduled task, file association, telemetry or updater is created.
- **No automatic launch**: there is no `[Run]` entry. The installer never starts LaptopCare during interactive, unattended or CI installation; users start it from the Start-menu shortcut.
- **Running application**: the app creates and owns the named mutex `LaptopCare.AppMutex` in `App.xaml.cs` while it is open. If another packaged instance already holds the mutex, the new instance exits with code 0 before loading settings or showing a window; the first window and mutex stay unchanged. `AppMutex=LaptopCare.AppMutex` in the installer makes both Setup and Uninstall stop and ask the user to close LaptopCare instead of replacing or deleting files in use. `CloseApplications=no` and `RestartApplications=no` prevent Restart Manager from closing or restarting the application automatically. In unattended mode the prompt is suppressed and the operation exits with a non-zero code without changing installed files.
- **Uninstall ownership**: the uninstaller removes only installer-owned files in the installation directory, the Start-menu shortcut and the current-user uninstall entry. There is no `[UninstallDelete]` entry and no user-data deletion. LaptopCare settings and history stay under `%LOCALAPPDATA%\LaptopCare`; exported reports are saved where the user chose them. Both are outside the installation directory and are preserved by default. If a user manually places unrelated files inside the installation directory, LaptopCare does not claim to know their ownership; the uninstaller does not add wildcard deletion rules.
- **Packaged explanations**: the staged payload includes `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`, `package-manifest.json`, `LaptopCare-win-x64.cdx.json`, `SHA256SUMS.txt` and `PORTABLE-README.txt`, which explain the unsigned development build, integrity-only checksums, SBOM scope and bundled runtime responsibility.

Installed-payload verification (`verify-installed`) applies the same package allowlist, required files, metadata, manifest, SBOM and per-file checksum checks as the portable package, with the two exact Inno uninstaller files allowed and required. It rejects missing uninstaller files, tampered payload files, tampered or missing SBOM content and any other extra file.

## Install, upgrade and uninstall commands

Installed copy, per user:

```powershell
Start-Process -FilePath ".\LaptopCare-win-x64-setup.exe" -Wait -PassThru
```

Unattended install, upgrade or reinstall for the current user only (no elevation prompt, no automatic app launch):

```powershell
$process = Start-Process -FilePath ".\LaptopCare-win-x64-setup.exe" -Wait -PassThru -ArgumentList @(
  '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/NOCLOSEAPPLICATIONS'
)
if ($process.ExitCode -ne 0) { throw "LaptopCare setup failed: $($process.ExitCode)" }
```

Use `/DIR="<absolute path>"` on the command line to override the default per-user directory for a scripted install. Paths with spaces and non-ASCII characters are supported. The default installation is `%LOCALAPPDATA%\Programs\LaptopCare`; the Start-menu shortcut is `%APPDATA%\Microsoft\Windows\Start Menu\Programs\LaptopCare.lnk`.

Upgrade or reinstall by running the same installer again for the same user. It reuses the previous installation directory and replaces installer-owned files; settings and history are untouched. If LaptopCare is running, close it in the app first. The installer does not close it for you and does not report a successful upgrade while it is still running.

Uninstall from Windows Settings (Apps > Installed apps > LaptopCare > Uninstall) or the uninstaller:

```powershell
$process = Start-Process -FilePath "$env:LOCALAPPDATA\Programs\LaptopCare\unins000.exe" -Wait -PassThru -ArgumentList @(
  '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
)
if ($process.ExitCode -ne 0) { throw "LaptopCare uninstall failed: $($process.ExitCode)" }
```

For a custom installation directory, run `unins000.exe` from that directory. Settings, activity history and exported reports are not removed.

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

The installer embeds the same verified staged files, including this manifest and the SBOM, so the installed copy records the same source commit, version, runtime versions, unsigned status and SBOM as the portable payload. `buildKind` remains `development-portable` because the manifest describes the staged portable payload; the installer is a per-user wrapper built from that payload. Verification checks the manifest schema and confirms the runtime versions match `LaptopCare.runtimeconfig.json`. Packaging writes no absolute workspace or publish paths to the manifest, SBOM or packaged README.

## Software bill of materials (SBOM)

The package and installer contain `LaptopCare-win-x64.cdx.json`, a CycloneDX 1.6 JSON SBOM generated from `LaptopCare.deps.json`, `LaptopCare.runtimeconfig.json`, `project.assets.json`, restored NuGet `.nuspec`/`.nupkg.sha512` metadata and the staged payload. It lists the LaptopCare application and project libraries and the bundled `Microsoft.NETCore.App.Runtime.win-x64` and `Microsoft.WindowsDesktop.App.Runtime.win-x64` packages. Test libraries and build tools (including the SDK apphost template and Inno Setup) are excluded; apphost template provenance is documented in [SBOM.md](SBOM.md). The SBOM records the source commit, version, RID, configuration, SDK, dependency relationships, supported NuGet purls, hashes, licence/supplier information only from authoritative metadata and explicit unknown markers. It is an inventory only: it is not a vulnerability assessment, security certification, legal audit, code signing or proof of publisher identity. A separate read-only CI audit queries solution packages and SBOM NuGet components for reported vulnerabilities and writes a sanitised summary; it is not a penetration test, VEX, native-binary audit or release approval. Full rules, metadata sources, gaps and runtime-update responsibility are in [SBOM.md](SBOM.md).

## Dependency and SBOM security audit (CI-only)

A separate read-only audit complements the SBOM and the package integrity checks. The Windows CI job runs it after package creation and before the installer build:

```powershell
dotnet run --project tools/LaptopCare.AuditTool/LaptopCare.AuditTool.csproj --configuration Release --no-build -- audit `
  --solution "LaptopCare.sln" `
  --sbom "artifacts/portable-package/LaptopCare-win-x64.cdx.json" `
  --summary "artifacts/security/sbom-audit-summary.txt"
```

- **Scanned**: `dotnet list LaptopCare.sln package --vulnerable --include-transitive --format json --no-restore` and `dotnet list LaptopCare.sln package --deprecated --format json --no-restore` for every solution project; the CycloneDX 1.6 structure and hash-format metadata of the shipped SBOM; and OSV.dev advisory queries for SBOM components with NuGet purls (the bundled runtime packs).
- **Pass/fail policy**: any reported vulnerability at any severity fails CI (exit 1). Deprecated package notices are reported but non-gating (currently `xunit` 2.9.3 `Legacy`). Non-zero command exits, timeouts, network/feed/API errors, HTTP failures, malformed or empty JSON and missing metadata fail CI as broken execution (exit 2) and are never treated as a clean result. The summary is uploaded as `laptopcare-security-audit` with `if: always()`; it contains no absolute workspace/user paths, machine names or secrets.
- **Sources and dates**: NuGet data comes from the live package source at scan time and OSV.dev is queried live; the summary records the UTC time. Neither response supplies a database version or snapshot date. No local advisory snapshot is pinned, and offline execution fails loudly rather than passing.
- **NOT covered**: this is not a penetration test, VEX, reachability analysis, native-binary audit, legal/licence audit, secret/malware scan, code-signing check, security certification or release approval. It does not audit individual native DLLs inside the runtime packs, OS components, drivers, Inno Setup, the .NET SDK/apphost template or packages outside the solution and SBOM. It does not replace `verify-dir`/`verify-zip`/`verify-installed` or checksum verification. The tool is CI-only and is not packaged; the payload allowlist and SBOM schema are unchanged. Full rules are in [SBOM.md](SBOM.md).

## Checksums and circular dependencies

`SHA256SUMS.txt` lists lowercase SHA-256 hashes for every package file except `SHA256SUMS.txt` and `package-manifest.json`. Those two files are excluded so the manifest and checksum list do not depend on their own hashes. The SBOM is written after the manifest and before `SHA256SUMS.txt`, so it is listed in `SHA256SUMS.txt`; its `laptopcare:payloadDigest` covers every shipped file except the SBOM, `SHA256SUMS.txt`, `unins000.exe` and `unins000.dat`. This avoids a circular hash: the SBOM does not hash itself or the checksum list, and the checksum list covers the SBOM. The separate ZIP sidecar `LaptopCare-win-x64-portable.zip.sha256` covers the complete ZIP, including the manifest, SBOM and checksum list. The separate installer sidecar `LaptopCare-win-x64-setup.exe.sha256` covers the complete installer executable.

Verification from a fresh extraction or installed directory checks:

- the sidecar hash and file name for the ZIP or installer (`verify-zip`, `verify-installer`);
- the presence of the required executable, runtime files, French resources, licence, notices, README, manifest, SBOM and checksum file;
- that every package file matches the explicit allowlist (JSON, executable, French resource and root `.dll` rules) and no forbidden or unexpected file is present, except the two required Inno uninstaller files in installed-payload verification;
- the manifest fields and runtime versions;
- that the checksum list contains no duplicates, missing files or unlisted payload files;
- that every listed payload file, including the SBOM, matches its SHA-256 hash;
- the SBOM format, component set, identifiers, dependency relationships, hashes, source commit/version/RID and payload digest against the manifest, dependency metadata and actual files.

The packaging tool uses the standard .NET SHA-256 implementation and ZIP extraction. On Windows, users can also verify the ZIP or installer with `Get-FileHash .\LaptopCare-win-x64-portable.zip -Algorithm SHA256` or `Get-FileHash .\LaptopCare-win-x64-setup.exe -Algorithm SHA256` and verify extracted files with the PowerShell loop or `sha256sum -c SHA256SUMS.txt` commands in `PORTABLE-README.txt`.

## Licence and third-party notices

The LaptopCare application projects have no NuGet runtime dependencies; xUnit and `Microsoft.NET.Test.Sdk` packages are test-only and are not distributed in the package. The self-contained package bundles the .NET runtime and Windows Desktop runtime restored for the build.

`THIRD-PARTY-NOTICES.txt` is assembled at package time from the licence and notice files supplied in the restored runtime packages:

- `Microsoft.NETCore.App.Runtime.win-x64`: `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`;
- `Microsoft.WindowsDesktop.App.Runtime.win-x64`: `LICENSE`.

Packaging fails if a supplied notice file is missing. The texts are copied verbatim with a short factual header that identifies the bundled runtime versions and states that the file is not a complete legal audit of every bundled binary. No licence or notice text is invented. Inno Setup is a build tool and is not included in the installer or installed directory. The SBOM lists the distributed components above with metadata-derived licence expressions and hashes, but it does not enumerate or audit every native binary inside the runtime packages and is not a full legal audit; see [SBOM.md](SBOM.md).

## Signing status

The portable package and the installer are **unsigned development builds**. No code signing certificate is configured or used. Checksums verify integrity only: they do not establish publisher identity, do not prove who built the package or installer, do not imply code signing or Windows SmartScreen acceptance and do not mean that Windows or an organisation accepts the build. The installer's own Authenticode signature is absent; the Inno Setup build-tool download signature only verifies the compiler download, not LaptopCare. No public release or Git tag is created. The design for future signing (options, credential handling and CI changes) is in [SIGNING_PLAN.md](SIGNING_PLAN.md); it adds no credentials or signing steps.

## Runtime security updates

This is a self-contained build: it bundles .NET and therefore does not use a machine-wide .NET installation that Windows Update or a service can patch separately. The bundled runtime files do not update themselves. To receive .NET runtime security updates, users must obtain a package rebuilt with an updated .NET runtime, new SBOM and new checksums. LaptopCare has no auto-updater, and an installed SBOM describes only the payload it was built with. This responsibility is stated in `PORTABLE-README.txt` and in the README.

## Automated Windows CI checks

The Windows CI job runs the portable publish, package and fresh-extraction `verify-zip` (which verifies the SBOM and its checksum), then builds the installer from the verified `artifacts/portable-package` stage and checks the installer checksum. `packaging/test-installer.ps1` then runs in PowerShell 7 with isolated test locations and checks exit codes and resulting state; each `verify-installed` call verifies the installed SBOM as well:

- records the runner account name, whether the current token has the Administrator role, whether the session is interactive, and the installer hash;
- creates synthetic `%LOCALAPPDATA%\LaptopCare\settings.json`, `activity.json` and an exported report file, and requires that no real LaptopCare data directory existed before the test;
- installs to the default per-user path with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOCLOSEAPPLICATIONS` and checks exit code 0, files, `verify-installed` payload verification, Start-menu shortcut target, current-user uninstall entry, absence of machine-wide/startup entries and absence of an automatically started `LaptopCare` process;
- uninstalls, polls until files, shortcut and uninstall entry are gone, and checks synthetic settings, history and exported report are unchanged;
- installs to a test directory with spaces and non-ASCII characters (`Laptop Care Tëst Ünïcode`), verifies the same state and payload, then tampers with an installed file before upgrade;
- holds the `LaptopCare.AppMutex` mutex in a separate test process to simulate a running application (the test does not launch the application GUI), checks that installation and uninstallation exit non-zero without changing installed files or ending the mutex holder;
- runs the installer again without `/DIR` to check upgrade/reinstallation reuses the previous directory, repairs the tampered file, keeps one shortcut and one uninstall entry, passes `verify-installed` and preserves synthetic data;
- uninstalls via `unins000.exe`, polls until installer-owned files, shortcut and uninstall entry are gone, and verifies synthetic settings, history and exported report remain.

The administrative-runner report is uploaded as `installer-validation.txt` with the installer artefact. It remains a separate result and is **not** standard-account evidence: the runner account has administrative rights even though the installer is forced to `PrivilegesRequired=lowest` and installs under the current user without elevation.

### Temporary standard-account validation

A separate Windows CI step runs `packaging/test-installer-standard-account.ps1` after the administrative-runner test and before artefact upload. It uses the same already verified `LaptopCare-win-x64-setup.exe`, the built `LaptopCare.PackageTool.dll` and the existing `packaging/test-installer.ps1` helpers; it does not rebuild application binaries. Its report is uploaded separately as `installer-standard-account-validation.txt`.

- **Disposable-runner guard**: the script refuses to run unless `GITHUB_ACTIONS=true` and `RUNNER_ENVIRONMENT=github-hosted`. It requires an elevated administrative caller only to create and remove the temporary local test account. It does not modify existing real accounts, UAC, remote access or machine-wide security policy.
- **Temporary local account**: each run generates a random local username (`lcsa` plus random hex) and a random password with `RandomNumberGenerator`. The password stays in a `SecureString` and is passed only through `Start-Process -Credential` with `-LoadUserProfile`; it is never written to source, logs, command output or uploaded artefacts. The account is confirmed not to be a member of the local Administrators group (SID `S-1-5-32-544`). It gets Modify access only to a unique shared test directory under `C:\Users\Public`, which holds copies of the installer, the built PackageTool output, the test scripts and the test temp directory.
- **Actual identity and privilege proof**: `packaging/standard-account-test-worker.ps1` runs as the temporary account and checks the child process's real token before running any installer test: token SID equals the generated account SID; the `Administrator` role in the token is false; the Administrators group SID is absent from the token; the token is not elevated (`TokenElevation`); and the profile environment matches the actual standard-account profile. It then sets the profile variables from the loaded standard profile (because `Start-Process -Credential` inherits some caller variables) and invokes the existing test helpers with `-AccountMode StandardAccount`, `-ExpectedAccountSid`, `-TempRoot`, `-PackageToolDll` and `-SmokeLaunch`. Failure to prove identity or privilege fails the step clearly.
- **Checks under the standard account**: the existing suite runs under that account: default install under the standard account's `%LOCALAPPDATA%\Programs\LaptopCare`, `verify-installed` payload/checksum verification, current-user uninstall entry, absence of HKLM/startup entries and automatic app launch, Start-menu shortcut target/working directory, synthetic settings/history/exported report preservation, uninstall, custom path with spaces and Latin-1 non-ASCII characters (`Laptop Care Tëst Ünïcode`), running-app mutex refusal for install and uninstall, upgrade/reinstallation reusing the previous directory and repairing a tampered file, single shortcut/uninstall entry, and custom-path uninstall. All exit codes and resulting state are checked.
- **Explicit smoke launch**: the stage starts the installed `LaptopCare.exe` under the same standard account after the default-install verification. It checks that the process stays running, creates the session mutex `LaptopCare.AppMutex` and a main window, accepts a graceful `CloseMainWindow()` request, exits with code 0 within 30 seconds, leaves synthetic data unchanged and leaves no app process running. It does not launch maintenance tools or interact with personal files. This is a startup/graceful-exit smoke check only, not proof of full GUI correctness; `-SkipSmokeLaunch` exists for diagnosis but CI leaves the smoke launch enabled.
- **Packaged recovery and single-instance smoke**: after the installer checks pass, the same temporary standard-account worker runs `packaging/packaged-recovery-smoke.ps1` against a copy of the verified `artifacts/portable-package` payload under the shared temporary directory. It uses only that temporary account's fresh profile `%LOCALAPPDATA%\LaptopCare`, never a real profile. It checks: (1) **first run** with no `settings.json` or `activity.json` creates the main window and `LaptopCare.AppMutex`, exits with code 0 on a graceful close, leaves no stray process, writes no settings/history files and adds or removes nothing outside the isolated app-data directory; (2) **corrupt `settings.json` startup recovery** with malformed JSON starts cleanly, exits 0 and leaves the corrupt file byte-for-byte unchanged; (3) **French (`fr`, 30 days) and English (`en`, 7 days) settings round-trip** leaves valid `settings.json` and `activity.json` bytes unchanged with no backup, temporary or rewritten file; and (4) **single-instance** behaviour with the first packaged instance holding the mutex: a second instance exits 0, the first stays alive with its window and mutex, no duplicate process remains and settings are unchanged after close. The script removes its isolated data directory and tracked processes in `finally`; cleanup failure fails the stage. The report omits account name, SID, machine name and paths, and the caller replaces the shared directory and machine name in child output. A failure emits a dedicated CI error annotation.
- **Actual corrupt-settings behaviour and limit**: settings are saved only on an explicit user settings change, not on load or exit. Therefore the packaged launch/exit check asserts that the corrupt file stays untouched and no `settings.json.corrupt` backup or rewritten valid file appears. The documented backup-before-overwrite and valid rewrite on the next settings save are covered by portable `PersistenceTests`, not by this packaged-exe check. The packaged smoke is not interactive GUI sign-off: it does not check dialogs, error-banner visuals or a settings save through the GUI, a real user profile, a clean Windows 11 VM, UAC/SmartScreen or screen-reader output.
- **Sanitised evidence and cleanup**: the privileged caller replaces the generated account name and SID with placeholders in child output and the final report before printing or upload; credentials are never recorded. In `finally`, it stops any remaining processes owned by the temporary account, removes the local user, removes the temporary profile (`Win32_UserProfile` with directory-removal fallback), deletes the shared temporary directory, disposes the secure password and checks that the account, profile and directory are gone. Cleanup failure fails the stage and is recorded in the report.
- **Observed result (run `50515019246`, run #126)**: Windows step 17 passed with child exit code 0. CI notices recorded `Temporary local standard account; SID match: True; Administrator role in current token: False; Elevated: False; Interactive session: True` and `child exit code: 0`; cleanup passed inside the stage. The separate administrative test (step 16) still recorded `runneradmin` with Administrator role True. Full report contents, account name and SID are not published (the report is sanitised and requires authenticated artefact download).

**Review decision:** keep this stage unchanged. [DECISIONS.md](DECISIONS.md) records the rationale: it gives the only automated standard-account evidence, and removing or simplifying it would weaken token proof, sanitisation, cleanup or smoke coverage. It remains a separate result and is not relabelled as manual or clean-VM evidence.

**Limits of the standard-account stage**: it runs on a GitHub-hosted Windows runner that still has an administrative caller and a generated local account, not on a clean Windows 11 x64 VM with a normal interactive user profile. It does not prove UAC or SmartScreen behaviour, policy-restricted devices, a real interactive desktop logon, real running-GUI prompt interaction, interactive dialogs, error-banner visuals or full GUI correctness. The smoke launch verifies process startup, mutex/main-window creation and graceful exit only. The packaged recovery/single-instance smoke verifies process-level first-run, corrupt-settings startup preservation, French/English settings-file preservation and second-instance exit against an isolated temporary profile, but it does not exercise a GUI settings save or the backup/rewrite path (covered by portable `PersistenceTests`). The path test covers spaces and Latin-1 non-ASCII characters; other Unicode scripts were not verified through the shortcut reader. **All manual checks 1–93**, including clean Windows 11 x64 VM, interactive GUI, accessibility, running-app prompt and signing/SmartScreen checks, remain outstanding and unrun and must not be relabelled as passed; see the prioritised runbook in [MANUAL_CHECKS.md](MANUAL_CHECKS.md).

### Startup and idle measurement CI stage

A separate Windows CI step runs `packaging/measure-startup-idle.ps1` after the standard-account installer validation and before artefact upload. It reuses the already verified `LaptopCare-win-x64-portable.zip` and checks its `.sha256` sidecar again; it does not rebuild application binaries. It is guarded to disposable GitHub-hosted Windows runners and requires an elevated caller only to create and remove a temporary local standard account. `packaging/measure-startup-idle-worker.ps1` proves the child token SID, non-administrator role, absence of the Administrators group SID and non-elevated token, and runs `tools/LaptopCare.MeasurementTool` against the extracted packaged `LaptopCare.exe` with a fresh profile. Application settings and history stay in the temporary profile; only harness-owned processes, account, profile and shared temporary directory are removed in `finally`, and cleanup failure fails the stage.

The harness measures startup time from process launch to the opt-in usable Home dashboard readiness event, settled private memory after 10 seconds, average idle CPU over 15 seconds and several fresh-process samples. Broken startup or measurement fails CI; roadmap target comparisons (2,000 ms startup, 120 MiB idle private memory, 1% idle CPU) are informational only. The runner was about 16 GiB and is not a documented 8 GB or 32 GB target configuration. Machine-readable `startup-idle-results.json` and human-readable `startup-idle-summary.txt` are uploaded as `laptopcare-performance-measurements`. Methodology, observed values, variability and limits are in [PERFORMANCE.md](PERFORMANCE.md). The measurement tool is not packaged and the payload allowlist is unchanged.

Observed Windows CI run `50552522199` (run #135) on `a22daab08d4b26407b133296052e35f4ebf89eaa` passed both jobs and step 18: 3/3 samples on `Microsoft Windows 10.0.26100`, 4 logical processors, 17,174,360,064 bytes total memory, 11,761,872,896 bytes available at start, temporary standard account, startup median 659.754 ms (first 1,295.625 ms; repeats 629.027 and 659.754 ms), settled private memory median 36.68 MiB and average idle CPU 0%. Run #134 (`fcca2aa`) recorded first startup 1,620.849 ms and repeat median 569.150 ms on the same runner image. These observations do not satisfy the documented 8 GB/32 GB target configurations and do not replace clean-VM, interactive or manual checks.

## Candidate record

At the end of the Windows job, `LaptopCare.PackageTool candidate-record` reads the finished outputs and writes one Markdown record. The record is also shown in the job log and run summary. It is never added to the ZIP or installer.

The step fails, and writes nothing, when an input is missing, a checksum or test result is bad, or a stated commit, version or installer hash disagrees. It also fails if the manual check IDs have a gap or a duplicate. If an installer or audit script changes the wording of its result lines, update the command too.

Some reports do not state a commit. The record says which ones are tied to the revision directly and which only come from the same run.

Use a record from a `main` run for acceptance testing. A pull request run builds a temporary merge commit, and its record says that it is not a release candidate. The worksheet starts with every check marked Unrun. The record authorises no signing, tag or release.

## Local validation

Packaged recovery and single-instance smoke increment (2026-12-20): local Linux Release build passed with 0 warnings and 0 errors; full portable tests passed 414 passed, 0 failed, 0 skipped. The packaged executable smoke checks run only in Windows CI under a temporary standard account. Windows CI run `50686080609` on code/script commit `c05b965ba85dfac7e6b4d232aeae250c6670ec22` passed on Linux (job `156402381411`, 9 steps) and Windows (job `156402381186`, 27 steps), including standard-account step 20 with the notice `Standard-account installer validation passed ... packaged recovery smoke passed: True`, and preserved Windows tests, package/SBOM verification, dependency audit, installer, standard-account and performance stages. All manual checks 1–93 remain unrun.

Dependency and SBOM audit increment (2026-12-20): local Linux Release build passed with 0 warnings and 0 errors; full portable tests passed 414 passed, 0 failed, 0 skipped. A real local audit against the generated SBOM exited 0 with `Result: PASSED` and no reported vulnerabilities (2 non-gating `xunit` deprecation notices). CI run `50658618118` on code head `644b3df0797fed607b76b0eac2b3c9fe8ae1da38` passed on Linux and Windows, including Windows audit step 13 and the `laptopcare-security-audit` artefact (id `17378729378`, 1,706 bytes, API digest `sha256:f11fd7efbb84eb24793cdcd6452343e6d3ee9999a4ced05fb7a3a6b926ea26c3`). All manual checks 1–93 remain unrun. The earlier package and SBOM validation record follows.

For the SBOM increment (Linux, .NET SDK 10.0.405; Windows CI run `50623577507` on code head `362560876a7cd4423af1841c08d103e5e53efd72` passed on both jobs): Release build passed with 0 warnings and 0 errors; portable tests passed **373 passed, 0 failed, 0 skipped**. RID-specific restore, publish, package, fresh-extraction `verify-zip`, installed-layout `verify-installed` and `verify-dir` passed with **263 payload files and 265 total files**, and the installer and installed-payload stages verified the same SBOM. Local ZIP SHA-256 `674e6d0823110b0e71891431fe4b6800615fc5075177be5add76221ddf4d93a1` (not a CI artefact). See [SBOM.md](SBOM.md) for details.

The earlier installer-increment local record follows:

On Linux with .NET SDK 10.0.405:

- Release build passed with 0 warnings and 0 errors.
- Portable tests passed: 276 passed, 0 failed, 0 skipped. Tests include the original `PortablePackageTests` plus new cases for strict payload allowlists, installer checksum creation/verification, installed-layout verification with the two Inno uninstaller files, rejection of missing uninstaller files and unexpected files, and confirmation that the portable allowlist still rejects uninstaller files.
- Local `dotnet publish` followed by `package` and `verify-zip` passed with the stricter policy: 262 payload files, 264 total files, no `.pdb` files. `installer-checksum` and `verify-installer` passed against a synthetic local fixture. The local ZIP SHA-256 was `e24dee591b20fa291b0f73f8c7d982afcc6f79a3f8b9725dedb9efafe28fb112` (not a CI artefact).
- The per-user installer itself cannot be built or executed on Linux because Inno Setup and Windows installation tests run only on Windows. The real installer was built and exercised in Windows CI.

**Windows CI run `50515019246`** (run #126) on code commit `589b6294bb4975f41de3870ea9d59122849db4f6` (branch `freebuff/phase6-standard-account-installer`): **success on both jobs**. Linux job `155867458399` passed the Release build and 276 portable tests. Windows job `155867457957` passed the build, portable and Windows tests, portable publish/package/verify and upload, pinned Inno Setup verification/install, installer build and checksum, the administrative-runner installer tests (step 16, separate result), the temporary standard-account stage (step 17) and installer artefact upload. The standard-account notices recorded `SID match: True; Administrator role in current token: False; Elevated: False; Interactive session: True` and `child exit code: 0`; the administrative-runner test still recorded `runnervm8z2it\runneradmin`, Administrator role True. Artefacts: `laptopcare-win-x64-portable` (id `17320468075`, 62,059,096 bytes, API digest `sha256:73dbb2b6f200426187a741d17cb152d8d26d9e1760149d779278136f90c73081`) and `laptopcare-win-x64-installer` (id `17320766281`, 45,200,942 bytes, API digest `sha256:473744997ae1d11657f33300175630302a7a3c7312c54e336c4bfff23505f142`), both expiring 2027-01-02. The installer artefact contains both `installer-validation.txt` and `installer-standard-account-validation.txt`; API size/digest cover the artefact archives, not standalone executables, and the exact installer SHA-256 is in the uploaded sidecar/reports. The previous PR #23 run `50504595042` passed administrative-runner installer validation only. Full details and limitations are in [STATUS.md](STATUS.md). Successful installation, hash verification and a startup smoke launch do not prove full GUI correctness; all manual checks 1–93 remain **blocked/unrun** until performed on a disposable Windows 11 x64 VM with the runbook in [MANUAL_CHECKS.md](MANUAL_CHECKS.md).
