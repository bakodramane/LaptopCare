LaptopCare package
==================

LaptopCare is a free, offline-first Windows maintenance dashboard for ordinary
laptop owners and standard accounts. This package is an unsigned development
build. It is not a signed release.

Run the portable copy
---------------------
1. Extract the whole ZIP to any local folder (paths with spaces are fine).
2. Start LaptopCare.exe. .NET 10 is bundled; no separate .NET installation is
   needed.
3. Supported target: Windows 11 x64. Windows 10 1809 or later is declared in
   the application manifest but is not the initially supported target.

Installed copy
--------------
The per-user Windows installer creates a Start-menu shortcut named LaptopCare
and installs under %LOCALAPPDATA%\Programs\LaptopCare by default. It requests
no elevation and makes no machine-wide changes. It adds no launch-at-sign-in,
service, scheduled task, file association, telemetry or updater. It never
starts LaptopCare automatically.

To upgrade, run the installer again for the same user. It reuses the previous
installation directory and replaces installer-owned files. If LaptopCare is
running, the installer and uninstaller ask you to close it first; they do not
close it for you and do not report success when it is still running.

To uninstall, use Settings > Apps > Installed apps > LaptopCare > Uninstall,
or run %LOCALAPPDATA%\Programs\LaptopCare\unins000.exe in PowerShell:
  & "$env:LOCALAPPDATA\Programs\LaptopCare\unins000.exe"
Uninstall removes only installer-owned files and the Start-menu shortcut.
LaptopCare settings and activity history under %LOCALAPPDATA%\LaptopCare and
exported reports are kept by default.

Unsigned build
--------------
The executable and installer are not code-signed. Windows may show an
unknown-publisher or SmartScreen warning. Checksums verify file integrity only.
They do not prove who built the package, do not establish publisher identity,
and do not mean that Windows or an organisation accepts the build.

Bundled runtime and security updates
------------------------------------
This self-contained build includes the .NET 10 runtime and Windows Desktop
runtime. Those runtime files do not update themselves. To receive .NET
runtime security updates, use a package rebuilt with an updated runtime,
SBOM and checksums. LaptopCare has no auto-updater; the included SBOM
describes only this build.

Checksums
---------
LaptopCare-win-x64-portable.zip.sha256 contains the SHA-256 of the final ZIP.
In PowerShell, from the folder that contains the ZIP:
  (Get-FileHash .\LaptopCare-win-x64-portable.zip -Algorithm SHA256).Hash.ToLower()
Compare the result with the hash in LaptopCare-win-x64-portable.zip.sha256.
LaptopCare-win-x64-setup.exe.sha256 is the equivalent separate checksum for
the installer executable.

SHA256SUMS.txt lists SHA-256 hashes for every payload file, the packaged
README, licence, notices and SBOM. It excludes package-manifest.json and
SHA256SUMS.txt themselves so these metadata files do not depend on their own
hashes. The ZIP sidecar hash covers the complete ZIP, including those metadata
files.

To verify extracted files in PowerShell:
  Get-Content .\SHA256SUMS.txt | ForEach-Object {
    $hash, $path = $_ -split '  ', 2
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLower() -ne $hash) {
      throw "Checksum mismatch: $path"
    }
  }

On systems with sha256sum (for example WSL): sha256sum -c SHA256SUMS.txt

Package contents
----------------
- LaptopCare.exe, createdump.exe and the self-contained runtime and application DLLs
- LaptopCare.deps.json and LaptopCare.runtimeconfig.json (the only allowed publish JSON files)
- the listed fr\*.resources.dll files (French resources)
- LICENSE.txt (LaptopCare MIT licence)
- THIRD-PARTY-NOTICES.txt (supplied .NET runtime licence and notice texts)
- PORTABLE-README.txt (this file)
- package-manifest.json (version, source commit, RID, configuration and SDK)
- LaptopCare-win-x64.cdx.json (CycloneDX 1.6 JSON SBOM inventory)
- SHA256SUMS.txt (payload, documentation, notice and SBOM checksums)

The SBOM is an inventory derived from build and restored package metadata. It
is not a vulnerability assessment, security certification, legal audit or
proof of publisher identity. Individual native files inside the runtime
packages are not separately listed or independently audited.

An installed copy also contains the Inno Setup uninstaller files unins000.exe
and unins000.dat. Those two files are permitted only by installed-payload
verification and are not part of the portable ZIP.

Local data
----------
LaptopCare stores settings and activity history under
%LOCALAPPDATA%\LaptopCare. The package builder accepts only the named
application and runtime files described above. It does not collect local
settings or history, and it does not scan file contents for secrets.
Checksums verify file integrity, not publisher identity or code signing.
