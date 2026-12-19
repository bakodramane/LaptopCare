# Code-signing plan (design only)

**Status:** design only. This document adds no credentials, signing steps, signed artefacts, tags or releases. The portable ZIP and the per-user installer remain **unsigned development builds**. See the signing status in [PACKAGING.md](PACKAGING.md).

## Goal and limits

Signing should let a user check that `LaptopCare.exe` and `LaptopCare-win-x64-setup.exe` were produced by the LaptopCare publisher and were not changed after signing. Signing does **not**:

- replace checksum, manifest, payload-allowlist or manual checks;
- guarantee that Windows SmartScreen or antivirus software accepts the build;
- make a self-contained runtime receive security updates;
- prove that the bundled third-party runtime binaries are safe.

SmartScreen reputation depends on the signing identity, the number of clean downloads and time. A newly signed build can still show a warning. The unsigned-build checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) stay unrun until a tester performs them on a clean VM.

## What to sign and in what order

Signing changes file bytes. The manifest, `SHA256SUMS.txt`, ZIP sidecar and installer sidecar must be created **after** signing so that every record matches the final bytes.

Future release build order:

1. Build and publish the application in Release as today.
2. Sign the publisher-owned application binary (`LaptopCare.exe` in the publish output or staged payload) with a timestamp authority. Do not sign third-party runtime files that LaptopCare did not build unless a licence and ownership review approves it.
3. Run the existing package step: verify the staged payload, write `package-manifest.json` (with the new signing status), write `SHA256SUMS.txt`, create the ZIP and verify the ZIP from a fresh extraction.
4. Build the installer with the pinned Inno Setup 7.1.1 from that staged payload.
5. Sign `LaptopCare-win-x64-setup.exe` with a timestamp authority.
6. Create and verify the installer checksum sidecar from the signed installer.
7. Verify Authenticode signatures and timestamps on the final executable and installer, then upload the release artefacts.

The current manifest field `signingStatus: unsigned` and `buildKind: development-portable` must stay accurate. A signed release needs a reviewed schema or value update and tests that accept the new status only when the signature is present and valid. Unsigned pull-request builds stay unsigned and must never be labelled signed.

## Signing options

| Option | Pros | Costs and constraints | Fit |
|---|---|---|---|
| OV code-signing certificate in a cloud HSM or hardware token | Standard Authenticode support; lower cost than EV; private key can be non-exportable | SmartScreen reputation generally builds over time; hardware or cloud signing service; renewal and identity checks | Reasonable minimum for public Windows builds |
| EV code-signing certificate in a cloud HSM or hardware token | Stronger identity checks; may build SmartScreen reputation sooner | Higher cost and more validation; still no SmartScreen guarantee; hardware/cloud signing service required | Reasonable when distribution volume justifies it |
| Microsoft Trusted Signing (Azure) | Managed short-lived certificates; no private key export; integrates with cloud signing identities | Account eligibility, region, policy, quota and cost checks; requires an Azure identity and service configuration | Preferred if eligibility and cost are acceptable |
| Self-signed certificate | Useful only to rehearse signing, timestamp and verification in a disposable environment | Not trusted by Windows or users; not suitable for distribution | Test only; never ship |
| No signing (current state) | No certificate or secret cost | Unknown publisher and SmartScreen warnings; checksums prove integrity only | Development builds only; not a public release |

**Recommendation:** choose a managed or hardware-backed private key, with Microsoft Trusted Signing as the first candidate and an OV/EV certificate in a cloud HSM as the fallback. Decide the publisher legal identity, budget and option before any public release. Do not create a self-signed public build.

## Secret and credential handling

- Store signing credentials only in a protected GitHub **Environment** (for example `release`) with required reviewers and restricted branches. Do not expose them to pull-request, fork or ordinary push jobs.
- Prefer short-lived credentials or federated identity (OIDC) over long-lived secrets. Use the smallest permission set: `contents: read`, `id-token: write` where federation is used, and no write token unless the job creates a release.
- Keep certificate files, private keys, passwords and service-account keys out of the repository, build logs, command output, artefacts, caches and chat. Never echo a secret or print environment dumps. Do not pass secrets to untrusted pull-request code.
- If a certificate file is unavoidable, store the certificate and its password as separate environment secrets, import it into a temporary certificate store inside the protected job, use it only for the signing step and remove it in `finally`. A non-exportable cloud or HSM key is preferred.
- Limit who can approve the environment, use branch protection and required reviews, rotate credentials, revoke a lost key or certificate and keep an audit record of signing runs. Document the expected secret **names** only, never values.

## Future CI changes

All current checks and allowlists stay as they are for ordinary pull requests and pushes.

1. Keep the existing unsigned build, package and installer workflow unchanged for pull requests.
2. Add a separate release workflow or protected manual job that runs from a reviewed commit or release tag. It needs the protected `release` environment.
3. In that job, sign the staged application binary before packaging and sign the installer after building it, with an RFC 3161 timestamp. Fail the job if signing, timestamping or verification fails; do not upload unsigned files as signed.
4. Regenerate the manifest, checksums and sidecars after signing. Update `LaptopCare.PackageTool` and tests to expect a signed status only when a valid Authenticode signature is present, and keep unsigned verification tests.
5. Verify the final signatures with `Get-AuthenticodeSignature` and `signtool verify /pa /all` (or the chosen provider's verification tool). Record the certificate subject, thumbprint, timestamp and source commit in the release record, without secret material.
6. Do not add a tag, release or publication step until the maintainer approves the release checklist, including passed manual checks from [MANUAL_CHECKS.md](MANUAL_CHECKS.md). A signing step alone is not release approval.

## Open decisions before implementation

- Publisher legal name and certificate subject.
- Signing provider, cost and account ownership.
- Which binaries are signed (publisher-owned application files only, or any additional owned components).
- Manifest schema and verification behaviour for signed builds.
- Secret owner, recovery contact and revocation procedure.
- Whether release builds are made from tags, a protected branch or a manual workflow dispatch.

This plan is documentation only. No credential, signing step, certificate, signature, release or tag is added by this change.
