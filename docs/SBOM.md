# Software bill of materials (SBOM) for the distributed payload

LaptopCare produces a **CycloneDX 1.6 JSON** SBOM named `LaptopCare-win-x64.cdx.json`. It is written into the verified staged payload, inside `LaptopCare-win-x64-portable.zip` and inside the per-user installer, because the installer packages the same verified stage without rebuilding or excluding files. The installed payload therefore contains the same SBOM as the portable payload.

The SBOM is an inventory of the actual shipped payload for one source commit, version and RID. It is **not** a vulnerability assessment, security certification, legal audit, code signing or proof of publisher identity. The package and installer remain unsigned development builds.

## Format and validation tooling

- Format: OWASP CycloneDX **1.6 JSON** (`bomFormat: CycloneDX`, `specVersion: 1.6`, `version: 1`).
- Generator: the existing zero-dependency `LaptopCare.PackageTool`; no new production package or charting/visualisation dependency is added.
- Schema validation: the portable tests validate the generated SBOM against the official CycloneDX 1.6 JSON schema embedded in `CycloneDX.Core` **12.1.2**, pinned exactly as a test-only package in `tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj`. It is the official .NET library from the OWASP CycloneDX project (Apache-2.0). It is used only by tests, is not shipped and is not a runtime or packaging dependency. Validation runs in the portable tests on Linux and Windows CI.

## Scope and components

Components and versions come from packaged dependency metadata, the restored runtime packages and the actual staged files, not from directory-name guesses.

| Component | Type | Version source | Licence and supplier | Shipped evidence |
|---|---|---|---|---|
| `LaptopCare` (root metadata component) | application | package manifest / `LaptopCare.deps.json` | MIT from `LICENSE.txt`; supplier explicitly marked unknown because repository metadata has no author or supplier field | SHA-256 of `LaptopCare.exe`; `laptopcare:managedAssemblySha256` for `LaptopCare.dll` |
| `LaptopCare.Application`, `LaptopCare.Core`, `LaptopCare.Windows` | library | project entries in `LaptopCare.deps.json` | MIT from `LICENSE.txt`; supplier explicitly marked unknown | SHA-256 of each project's primary runtime assembly listed in `LaptopCare.deps.json` |
| `Microsoft.NETCore.App.Runtime.win-x64` | framework | runtime pack entry in `LaptopCare.deps.json`, cross-checked against `LaptopCare.runtimeconfig.json` and `project.assets.json` | supplier `Microsoft` and MIT expression from the restored NuGet `.nuspec` | NuGet purl, SHA-512 of `.nupkg.sha512` converted to hex, dependency-asset count and digest of the runtime/native assets listed in `LaptopCare.deps.json` |
| `Microsoft.WindowsDesktop.App.Runtime.win-x64` | framework | same sources | supplier `Microsoft` and MIT expression from the restored NuGet `.nuspec` | same evidence; the dependency-asset digest covers the assets listed in `LaptopCare.deps.json`, while additional shipped WPF French satellite resources are covered by the whole-payload digest |

There are **no separate third-party runtime NuGet packages** in `LaptopCare.deps.json`. The application projects have no NuGet runtime dependencies. Test libraries (`xUnit`, `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`) and build/reference packages (for example `Microsoft.AspNetCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Ref`) are intentionally excluded. Inno Setup is also excluded: it is a build tool and is not installed or shipped.

**Build-tool provenance (not a shipped component):** the `win-x64` apphost template from `Microsoft.NETCore.App.Host.win-x64` is consumed at build time to create `LaptopCare.exe`. It is not listed as a separate SBOM component: on Windows the SDK may use its installed host pack (it does not appear in `project.assets.json` `downloadDependencies` or the NuGet cache), while the Linux cross-build restores it as a NuGet package. Its output is covered by the `LaptopCare.exe` hash and payload digest. No supplier, licence or package hash is claimed for this build-time template. The .NET SDK version and Inno Setup version are recorded as build-tool provenance, not as shipped components.

The restored runtime package `.nuspec` also supplies the `Microsoft` supplier, the `MIT` expression, `https://dot.net/` website and the `https://github.com/dotnet/dotnet` repository URL/commit external reference where those metadata fields are present. Missing supplier or licence metadata is not invented: the generator omits the field and writes an explicit `laptopcare:supplierStatus` or `laptopcare:licenseStatus` property. Missing required files, restored runtime `.nuspec` metadata, `.nupkg.sha512` metadata or `project.assets.json` runtime-pack entries fail packaging.

## Metadata sources

- `package-manifest.json`: application version, source commit, RID, configuration and SDK version.
- `LaptopCare.deps.json`: project and runtime-pack library entries, versions, runtime/native asset lists and dependency relationships. Unknown library types fail closed.
- `LaptopCare.runtimeconfig.json`: bundled `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` versions, cross-checked with `LaptopCare.deps.json`.
- `src/LaptopCare.Desktop/obj/project.assets.json`: RID-specific restore `downloadDependencies` for the runtime packs. Run `dotnet restore src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --runtime win-x64 -p:SelfContained=true --force` before publishing and packaging, then pass this file as `--assets-file`; plain `dotnet restore` omits the runtime-pack entries.
- Restored NuGet packages under the global packages folder: `.nuspec` metadata and `.nupkg.sha512` for `Microsoft.NETCore.App.Runtime.win-x64` and `Microsoft.WindowsDesktop.App.Runtime.win-x64`. The package directory is found by matching the parsed `.nuspec` id and version, not by trusting a directory name.
- Staged payload files: SHA-256 hashes, dependency-asset digest and whole-payload digest from the actual files copied into the package.
- `LICENSE.txt`: project MIT licence expression.

The dependency graph records the root `LaptopCare` application depending on the three project libraries and both runtime packages; `LaptopCare.Application` depends on `LaptopCare.Core`; `LaptopCare.Windows` depends on `LaptopCare.Application`; the runtime packages have no further dependencies.

## Integrity, checksums and no circular dependency

The SBOM is bound to the exact build and payload without a circular hash:

1. The package manifest is written first.
2. The SBOM is generated with `laptopcare:sourceCommit`, version, RID, configuration and SDK properties, the component list and `laptopcare:payloadDigest`. The payload digest is SHA-256 over sorted `<relative path>\n<sha256>\n` entries for every shipped file except `LaptopCare-win-x64.cdx.json`, `SHA256SUMS.txt`, `unins000.exe` and `unins000.dat`. It therefore covers the manifest, documents, licence, notices, executable, application assemblies, runtime files and French resources.
3. `SHA256SUMS.txt` is written after the SBOM and includes the SBOM's own SHA-256, while still excluding `package-manifest.json` and `SHA256SUMS.txt` itself.
4. The ZIP and installer sidecars cover the complete archives or executable.

`verify-dir`, `verify-zip` (fresh extraction) and `verify-installed` check the checksum list, the manifest and the SBOM. SBOM verification confirms the format/spec version, application name/version, source commit, RID, configuration, SDK, payload digest, metadata-component hashes, exact component set and versions against `LaptopCare.deps.json` and the runtime config, project assembly hashes, runtime dependency-asset digests, dependency relationships and package hash shape. Missing SBOM, changed SBOM content with a stale checksum, or changed JSON with an updated checksum is rejected. Installed verification excludes only the two Inno-owned uninstaller files from the payload digest; it verifies the same SBOM content as the portable payload.

Checksums and SBOM content are separate from the other assurance claims:

- **Checksums and SBOM verification**: integrity and content consistency of the built package/installer only.
- **SBOM completeness**: scope is the shipped payload components listed above; it does not enumerate individual native files inside runtime packages or OS components.
- **Vulnerability assessment**: none is performed. No vulnerability database, scanner, VEX or security score is included.
- **Publisher authentication**: none. Builds are unsigned; checksums and SBOM do not establish who built the package or that Windows/SmartScreen accepts it.

## Commands

The package workflow is documented in [PACKAGING.md](PACKAGING.md). The SBOM-specific checks are part of the existing commands:

```powershell
dotnet restore src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --runtime win-x64 -p:SelfContained=true --force
dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -p:DebugSymbols=false -o artifacts/portable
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

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release --no-build -- verify-zip `
  --zip "artifacts/LaptopCare-win-x64-portable.zip" `
  --checksum-file "artifacts/LaptopCare-win-x64-portable.zip.sha256"

dotnet run --project tools/LaptopCare.PackageTool/LaptopCare.PackageTool.csproj --configuration Release --no-build -- verify-installed `
  --install-dir "<installed directory>"
```

`verify-zip` prints `SBOM verified` after checksum and fresh-extraction verification. `verify-installed` prints `SBOM verified` after installed-payload verification; the installer tests call it after default install, custom-path install and upgrade. The portable package test suite validates the CycloneDX 1.6 schema and negative cases:

```bash
dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build --filter "FullyQualifiedName~PortablePackageTests"
```

## Known gaps and limitations

- The LaptopCare supplier is recorded as unknown because repository metadata has no author or supplier field; no supplier is invented.
- Supplier and licence expressions for runtime packages come from restored NuGet `.nuspec` metadata. Individual third-party or native components bundled inside the runtime packages are not listed separately or independently audited. Supplied runtime notice texts remain in `THIRD-PARTY-NOTICES.txt`; they are not replaced by the SBOM.
- No CPEs, SWHIDs, Omnibor IDs, signatures, VEX or vulnerability data are generated. Only supported identifiers derived from established metadata are included: NuGet purls for restored packages and package/project hashes.
- The SBOM does not cover Windows OS components, build tools (the .NET SDK, the apphost template and Inno Setup), test libraries, the separate measurement tools or the Inno Setup uninstaller files. `unins000.exe` and `unins000.dat` are installer-owned and excluded from the payload digest.
- The SBOM is a point-in-time description of one build. It is not a security review, legal audit, completeness proof or release-readiness statement. No claim is made that every bundled native binary was audited.
- The self-contained .NET runtime does not update itself. A runtime security update requires a rebuilt package with a new runtime version, new SBOM and new checksums. LaptopCare has no auto-updater; an old SBOM describes only the old payload.
- The SBOM is not code-signed and is not published to a transparency log. Checksums protect against accidental corruption and simple tampering in transit; they do not authenticate the publisher.

## Validation

- **Local Linux, .NET SDK 10.0.405**: Release build passed with 0 warnings and 0 errors. Full portable tests passed **373 passed, 0 failed, 0 skipped**, including 10 new package/SBOM cases and official CycloneDX 1.6 schema validation. A local `win-x64` publish, `package`, fresh-extraction `verify-zip`, installed-layout `verify-installed` and `verify-dir` passed with **263 payload files and 265 total files**; the SBOM was **8,091 bytes**, contained no absolute workspace/user paths, and matched between the staged and installed payloads. Local ZIP SHA-256 `674e6d0823110b0e71891431fe4b6800615fc5075177be5add76221ddf4d93a1` (not a CI artefact).
- **Windows CI run `50623577507` on code head `362560876a7cd4423af1841c08d103e5e53efd72`**: **success** on the Linux and Windows jobs. The Linux job passed the Release build and 373 portable tests, including CycloneDX 1.6 schema validation. Windows job steps 10–22 passed: RID-specific restore, self-contained win-x64 publish, package creation with SBOM, fresh-extraction `verify-zip` with `SBOM verified`, installer build from the verified stage without rebuilding, installer checksum verification, administrative-runner and temporary-standard-account installer validation with installed-payload `SBOM verified`, preserved startup/idle and folder-scan measurement stages, and artefact uploads. CI artefacts: `laptopcare-win-x64-portable` id `17364324101`, 62,069,040 bytes, API digest `sha256:378a6a866289eeb7052c53453bce0e9b5d9de9324fd79c4d5ab66fd8ffa5d783`; `laptopcare-win-x64-installer` id `17365396579`, 45,212,364 bytes, API digest `sha256:48fdfe2f06d075ef06688f94e2bddb478de2d1adf12c0a1c8c71e2d110c49b3b`; `laptopcare-performance-measurements` id `17364823178`, 10,788 bytes, API digest `sha256:666f13511a7aa16be560ab9093a78f7185b2a45d4edd714f95030dd4f1e049b4`. API sizes/digests cover the uploaded artefact archives. The final documentation commit changes documentation only; its CI result and full limits are recorded in [STATUS.md](STATUS.md) and the pull-request handover.
