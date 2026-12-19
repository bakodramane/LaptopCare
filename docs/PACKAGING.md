# Distribution packages: contents, build provenance and per-user installer (Phase 6 distribution)

This document describes the self-contained `win-x64` portable ZIP and the per-user Windows installer built from the same verified staged payload. It does not publish a release, create a tag, add code signing or use signing credentials.

## Build workflow

The CI Windows job and a local Windows or Linux checkout use the same commands up to the portable package:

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

The `package` command builds `artifacts/portable-package`, writes the metadata files, verifies the staged directory, creates the ZIP and verifies the ZIP from a fresh temporary extraction. The CI workflow then runs `verify-zip` again as a separate step before uploading the portable artefact.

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
| `installer-validation.txt` | `artifacts/` and CI artefact `laptopcare-win-x64-installer` | CI installer test log with the runner account's observed privilege context |
| `package-manifest.json` | Inside the ZIP and the installation | Machine-readable build provenance |
| `SHA256SUMS.txt` | Inside the ZIP and the installation | Per-file SHA-256 checksums of the package payload and packaged documentation/licence files |

The CI artefact retention is 14 days. These are development build artefacts, not a release.

## Package contents

The ZIP root and the installed application directory contain:

- `LaptopCare.exe` and the self-contained runtime files required to run the app without a separate .NET installation.
- `fr/*.resources.dll`, including `fr/LaptopCare.Core.resources.dll` for French resources.
- `LICENSE.txt`, a copy of the project MIT licence.
- `THIRD-PARTY-NOTICES.txt`, containing the supplied licence and notice texts for the bundled .NET runtime.
- `PORTABLE-README.txt`, a concise user-facing guide for extracting, running, installing, uninstalling and verifying the package, and for the unsigned build and bundled runtime updates.
- `package-manifest.json`, the build provenance manifest.
- `SHA256SUMS.txt`, the per-file SHA-256 list.

The installed directory additionally contains the Inno Setup uninstaller files `unins000.exe` and `unins000.dat`. Those two exact names are accepted only by installed-payload verification and are not part of the portable ZIP or its allowlist.

The payload policy is a filename allowlist, applied identically during packaging, directory verification, ZIP verification and installed-payload verification:

- Root-level `.json` files: only `LaptopCare.deps.json` and `LaptopCare.runtimeconfig.json`. Other root-level JSON files, including `credentials.json`, `secrets.json`, environment dumps and any innocuous unexpected JSON file, are rejected even if their checksum is valid and listed in `SHA256SUMS.txt`.
- Root-level executable files: only `LaptopCare.exe` and `createdump.exe` (the runtime crash-dump helper) in the package; installed-payload verification also accepts only `unins000.exe`, and requires both `unins000.exe` and `unins000.dat`. Other executable names are rejected.
- French resources: only the explicit `fr/*.resources.dll` names in `AllowedFrenchResourceFiles` in `tools/LaptopCare.PackageTool/PortablePackage.cs` (the bundled WPF resources and `fr/LaptopCare.Core.resources.dll`). Other `fr` resource names are rejected.
- Root-level `.dll` files: allowed for the self-contained .NET runtime and LaptopCare application assemblies. This is an extension allowance, not a content scan or a check against `LaptopCare.deps.json`; a stray or renamed `.dll` in the publish output would be accepted if listed in `SHA256SUMS.txt`, and an unlisted `.dll` fails checksum coverage.
- Named metadata files: `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`, `PORTABLE-README.txt`, `package-manifest.json` and `SHA256SUMS.txt`. Package verification skips the allowlist for these exact names because they are required package metadata; a publish-output file with one of those names is rejected because it is not an allowed published file.

Debug symbols are not published (`DebugType=None`, `DebugSymbols=false`). Hidden files or directories, nested directories other than the listed `fr` resources, debug symbols (`.pdb`), source and project files, solution files, test results (`.trx`), logs, caches, archives, NuGet packages, local `settings.json` and `activity.json` and other files outside the policy are rejected. Packaging fails if a publish file is not permitted, any required payload file or notice is missing, or checksum or metadata verification fails. This policy limits accidental packaging of unexpected publish files. It is not a secret scanner or a malware scanner and cannot prove that an allowed file contains no sensitive or unwanted content.

## Updating the payload allowlist

When an intentional application or runtime change adds or removes a published JSON file, executable file or French resource file, packaging fails closed with an error that names the unexpected file and, for JSON and executable files, lists the allowed names. Update the matching explicit array in `tools/LaptopCare.PackageTool/PortablePackage.cs` (`AllowedPublishJsonFiles`, `AllowedExecutableFiles`, `AllowedFrenchResourceFiles` or the required payload list), update `PortablePackageTests` fixtures and negative cases, and run the Release build, portable tests and Windows CI packaging and fresh-extraction verification before merging. Runtime updates may change the root `.dll` set; root `.dll` names are accepted without a fixed list for that reason. Do not add wildcard JSON or executable extensions to fix a failure. Do not add uninstaller names to the portable allowlist: the two exact uninstaller names are accepted only by `VerifyInstalled`.

## Installer design and ownership

`packaging/installer.iss` defines:

- **Application identity**: fixed Inno Setup `AppId={{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}` and display name `LaptopCare`. The same identity is used for installation, upgrade/reinstallation and uninstallation, so upgrades replace the same per-user installation instead of creating a second entry.
- **Per-user installation**: `PrivilegesRequired=lowest`, no elevation override, and `DefaultDirName={autopf}\LaptopCare`, which resolves to `%LOCALAPPDATA%\Programs\LaptopCare` for a standard user. `UsePreviousAppDir=yes` reuses the previous installation directory on upgrade. The installation directory page is disabled for predictable ownership, but `/DIR="<absolute path>"` remains supported for scripted or test installs, including paths with spaces and non-ASCII characters.
- **Shortcut and uninstall entry**: one Start-menu shortcut `{userprograms}\LaptopCare.lnk` pointing to `{app}\LaptopCare.exe`, and the standard Inno current-user uninstall entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}_is1`. No desktop shortcut, launch-at-sign-in entry, service, scheduled task, file association, telemetry or updater is created.
- **No automatic launch**: there is no `[Run]` entry. The installer never starts LaptopCare during interactive, unattended or CI installation; users start it from the Start-menu shortcut.
- **Running application**: the app creates the named mutex `LaptopCare.AppMutex` in `App.xaml.cs` while it is open. `AppMutex=LaptopCare.AppMutex` in the installer makes both Setup and Uninstall stop and ask the user to close LaptopCare instead of replacing or deleting files in use. `CloseApplications=no` and `RestartApplications=no` prevent Restart Manager from closing or restarting the application automatically. In unattended mode the prompt is suppressed and the operation exits with a non-zero code without changing installed files.
- **Uninstall ownership**: the uninstaller removes only installer-owned files in the installation directory, the Start-menu shortcut and the current-user uninstall entry. There is no `[UninstallDelete]` entry and no user-data deletion. LaptopCare settings and history stay under `%LOCALAPPDATA%\LaptopCare`; exported reports are saved where the user chose them. Both are outside the installation directory and are preserved by default. If a user manually places unrelated files inside the installation directory, LaptopCare does not claim to know their ownership; the uninstaller does not add wildcard deletion rules.
- **Packaged explanations**: the staged payload includes `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`, `package-manifest.json`, `SHA256SUMS.txt` and `PORTABLE-README.txt`, which explain the unsigned development build, integrity-only checksums and bundled runtime responsibility.

Installed-payload verification (`verify-installed`) applies the same package allowlist, required files, metadata, manifest and per-file checksum checks as the portable package, with the two exact Inno uninstaller files allowed and required. It rejects missing uninstaller files, tampered payload files and any other extra file.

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

The installer embeds the same verified staged files, including this manifest, so the installed copy records the same source commit, version, runtime versions and unsigned status. `buildKind` remains `development-portable` because the manifest describes the staged portable payload; the installer is a per-user wrapper built from that payload. Verification checks the manifest schema and confirms the runtime versions match `LaptopCare.runtimeconfig.json`. Packaging writes no absolute workspace or publish paths to the manifest or packaged README.

## Checksums and circular dependencies

`SHA256SUMS.txt` lists lowercase SHA-256 hashes for every package file except `SHA256SUMS.txt` and `package-manifest.json`. Those two metadata files are excluded so the manifest and checksum list do not depend on their own hashes. The separate ZIP sidecar `LaptopCare-win-x64-portable.zip.sha256` covers the complete ZIP, including those metadata files. The separate installer sidecar `LaptopCare-win-x64-setup.exe.sha256` covers the complete installer executable.

Verification from a fresh extraction or installed directory checks:

- the sidecar hash and file name for the ZIP or installer (`verify-zip`, `verify-installer`);
- the presence of the required executable, runtime files, French resources, licence, notices, README, manifest and checksum file;
- that every package file matches the explicit allowlist (JSON, executable, French resource and root `.dll` rules) and no forbidden or unexpected file is present, except the two required Inno uninstaller files in installed-payload verification;
- the manifest fields and runtime versions;
- that the checksum list contains no duplicates, missing files or unlisted payload files;
- that every listed payload file matches its SHA-256 hash.

The packaging tool uses the standard .NET SHA-256 implementation and ZIP extraction. On Windows, users can also verify the ZIP or installer with `Get-FileHash .\LaptopCare-win-x64-portable.zip -Algorithm SHA256` or `Get-FileHash .\LaptopCare-win-x64-setup.exe -Algorithm SHA256` and verify extracted files with the PowerShell loop or `sha256sum -c SHA256SUMS.txt` commands in `PORTABLE-README.txt`.

## Licence and third-party notices

The LaptopCare application projects have no NuGet runtime dependencies; xUnit and `Microsoft.NET.Test.Sdk` packages are test-only and are not distributed in the package. The self-contained package bundles the .NET runtime and Windows Desktop runtime restored for the build.

`THIRD-PARTY-NOTICES.txt` is assembled at package time from the licence and notice files supplied in the restored runtime packages:

- `Microsoft.NETCore.App.Runtime.win-x64`: `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`;
- `Microsoft.WindowsDesktop.App.Runtime.win-x64`: `LICENSE`.

Packaging fails if a supplied notice file is missing. The texts are copied verbatim with a short factual header that identifies the bundled runtime versions and states that the file is not a complete legal audit of every bundled binary. No licence or notice text is invented. Inno Setup is a build tool and is not included in the installer or installed directory. This increment does not produce a full legal audit of every transitive component or a complete SBOM; those remain distribution limitations.

## Signing status

The portable package and the installer are **unsigned development builds**. No code signing certificate is configured or used. Checksums verify integrity only: they do not establish publisher identity, do not prove who built the package or installer, do not imply code signing or Windows SmartScreen acceptance and do not mean that Windows or an organisation accepts the build. The installer's own Authenticode signature is absent; the Inno Setup build-tool download signature only verifies the compiler download, not LaptopCare. No public release or Git tag is created.

## Runtime security updates

This is a self-contained build: it bundles .NET and therefore does not use a machine-wide .NET installation that Windows Update or a service can patch separately. The bundled runtime files do not update themselves. To receive .NET runtime security updates, users must obtain a package rebuilt with an updated .NET runtime. LaptopCare has no auto-updater. This responsibility is stated in `PORTABLE-README.txt` and in the README.

## Automated Windows CI checks

The Windows CI job runs the portable publish, package and fresh-extraction `verify-zip`, then builds the installer from the verified `artifacts/portable-package` stage and checks the installer checksum. `packaging/test-installer.ps1` then runs in PowerShell 7 with isolated test locations and checks exit codes and resulting state:

- records the runner account name, whether the current token has the Administrator role, whether the session is interactive, and the installer hash;
- creates synthetic `%LOCALAPPDATA%\LaptopCare\settings.json`, `activity.json` and an exported report file, and requires that no real LaptopCare data directory existed before the test;
- installs to the default per-user path with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOCLOSEAPPLICATIONS` and checks exit code 0, files, `verify-installed` payload verification, Start-menu shortcut target, current-user uninstall entry, absence of machine-wide/startup entries and absence of an automatically started `LaptopCare` process;
- uninstalls, polls until files, shortcut and uninstall entry are gone, and checks synthetic settings, history and exported report are unchanged;
- installs to a test directory with spaces and non-ASCII characters (`Laptop Care Tëst Ünïcode`), verifies the same state and payload, then tampers with an installed file before upgrade;
- holds the `LaptopCare.AppMutex` mutex in a separate test process to simulate a running application (the test does not launch the application GUI), checks that installation and uninstallation exit non-zero without changing installed files or ending the mutex holder;
- runs the installer again without `/DIR` to check upgrade/reinstallation reuses the previous directory, repairs the tampered file, keeps one shortcut and one uninstall entry, passes `verify-installed` and preserves synthetic data;
- uninstalls via `unins000.exe`, polls until installer-owned files, shortcut and uninstall entry are gone, and verifies synthetic settings, history and exported report remain.

The report is uploaded as `installer-validation.txt` with the installer artefact.

An installation tested on a GitHub-hosted administrative runner does **not** prove standard-account compatibility, because the runner account has administrative rights even though the installer is forced to `PrivilegesRequired=lowest` and the CI installs under the current user without elevation. Clean Windows 11 x64 VM, standard-account, interactive GUI, SmartScreen and signing checks remain outstanding.

## Local validation

On Linux with .NET SDK 10.0.405:

- Release build passed with 0 warnings and 0 errors.
- Portable tests passed: 276 passed, 0 failed, 0 skipped. Tests include the original `PortablePackageTests` plus new cases for strict payload allowlists, installer checksum creation/verification, installed-layout verification with the two Inno uninstaller files, rejection of missing uninstaller files and unexpected files, and confirmation that the portable allowlist still rejects uninstaller files.
- Local `dotnet publish` followed by `package` and `verify-zip` passed with the stricter policy: 262 payload files, 264 total files, no `.pdb` files. `installer-checksum` and `verify-installer` passed against a synthetic local fixture. The local ZIP SHA-256 was `e24dee591b20fa291b0f73f8c7d982afcc6f79a3f8b9725dedb9efafe28fb112` (not a CI artefact).
- The per-user installer itself cannot be built or executed on Linux because Inno Setup and Windows installation tests run only on Windows. The real installer was built and exercised in Windows CI.

**Windows CI run `50504595042`** (run #114) on code commit `c20cb684403c8f9cec5974dcb935a4a1c5286fa2`: success on both jobs. The Windows job installed the pinned, hash- and Authenticode-verified Inno Setup, built the installer from the verified staged payload, verified its checksum, and passed all installer checks (default per-user install, installed-payload verification, custom path with spaces/non-ASCII, upgrade/reinstallation, running-app mutex refusal, uninstall and synthetic data preservation). The recorded runner context was `runnervm8z2it\runneradmin` with Administrator role in current token `True` and interactive session `True`; it is an administrative runner, not standard-account evidence. Artefacts: `laptopcare-win-x64-portable` (id `17316626729`, 62,059,065 bytes, API digest `sha256:6792d0e0421cd5a6da12eb5f1372edeb86412c82c024f34cadd3430465212127`) and `laptopcare-win-x64-installer` (id `17316177450`, 45,199,687 bytes, API digest `sha256:aba4c5966d80d7bf2c6da575b89f1ab6ae20de14e1108f373b919254ed0ec3ec`), both expiring 2027-01-02. The API size/digest cover the artefact archives; the standalone installer SHA-256 is in the uploaded sidecar and `installer-validation.txt`. Full details and limitations are in [STATUS.md](STATUS.md). Successful installation and hash verification do not prove that the GUI starts or works; clean Windows manual checks remain in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) as checks 80–88 and remain **blocked/unrun** until performed on a disposable Windows 11 x64 VM.
