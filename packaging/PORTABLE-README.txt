LaptopCare portable package
===========================

LaptopCare is a free, offline-first Windows maintenance dashboard for ordinary
laptop owners and standard accounts. This portable package is an unsigned
development build. It is not a signed release.

Run
---
1. Extract the whole ZIP to any local folder (paths with spaces are fine).
2. Start LaptopCare.exe. .NET 10 is bundled; no separate .NET installation is
   needed.
3. Supported target: Windows 11 x64. Windows 10 1809 or later is declared in
   the application manifest but is not the initially supported target.

Unsigned build
--------------
The executable is not code-signed. Windows may show an unknown-publisher or
SmartScreen warning. Checksums verify file integrity only. They do not prove
who built the package, do not establish publisher identity, and do not mean
that Windows or an organisation accepts the build.

Bundled runtime and security updates
------------------------------------
This self-contained build includes the .NET 10 runtime and Windows Desktop
runtime. Those runtime files do not update themselves. To receive .NET
runtime security updates, use a package rebuilt with an updated runtime.
LaptopCare has no auto-updater.

Checksums
---------
LaptopCare-win-x64-portable.zip.sha256 contains the SHA-256 of the final ZIP.
In PowerShell, from the folder that contains the ZIP:
  (Get-FileHash .\LaptopCare-win-x64-portable.zip -Algorithm SHA256).Hash.ToLower()
Compare the result with the hash in LaptopCare-win-x64-portable.zip.sha256.

SHA256SUMS.txt lists SHA-256 hashes for every payload file and for the packaged
README, licence and notices. It excludes package-manifest.json and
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
- SHA256SUMS.txt (payload checksums)

Local data
----------
LaptopCare stores settings and activity history under
%LOCALAPPDATA%\LaptopCare. The package builder accepts only the named
application and runtime files described above. It does not collect local
settings or history, and it does not scan file contents for secrets.
Checksums verify file integrity, not publisher identity or code signing.
