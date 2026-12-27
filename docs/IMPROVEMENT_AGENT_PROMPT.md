# LaptopCare implementation agent prompt

For a supervised session, give the worker the [GPT‑6.2 work order](GPT62_WORK_ORDER.md). The orchestrator follows the [independent review checklist](ORCHESTRATOR_REVIEW.md).

Use the following instructions for one implementation session. Start with milestone A unless the maintainer names a different milestone from the [review and plan](APP_REVIEW_AND_IMPROVEMENT_PLAN.md). For a later milestone, substitute its scope, evidence and acceptance tests for the persistence-specific sections below. Retain the operating rules, validation and handover requirements.

## Your assignment

You are maintaining LaptopCare, an offline .NET 10 WPF dashboard for ordinary Windows 11 users running without elevation. Deliver one small, tested change that prevents an older LaptopCare build from silently replacing settings or activity written by an unsupported schema. Keep startup usable and make failures honest. Stop after the selected milestone.

## Establish the baseline

1. Read `instructions/AGENTS.md`, `README.md`, `docs/DECISIONS.md`, the current handover in `docs/STATUS.md`, `docs/ACTIVITY_RETENTION.md` and section A of the review. Check for additional applicable agent instructions. The review describes `1566640d82159090c12f22615f4f0f4796891945`. Verify findings against the actual checkout.
2. Check the repository identity, branch, HEAD, working tree and relevant remote refs. Use the existing isolated checkout and a non-default task branch. Do not create a worktree unless explicitly requested. Preserve unrelated edits. If the behaviour is already fixed, show the tests that prove it and report any remaining gap.
3. Use the SDK selected by `global.json` and the environment's startup instructions. Run the portable baseline below. Record pre-existing failures separately. Identify the smallest relevant test set before editing.
4. Trace startup and write paths through `App.xaml.cs`, `AtomicJson`, `JsonSettingsStore`, `JsonActivityStore`, `MaintenanceActionService` and `ActivityViewModel`. Check the packaged recovery scripts and existing wrong-schema tests before proposing a change.

## First prove the problem

Use temporary synthetic files in the portable test project's existing fixture. Do not access a real user profile. Start with the two schema 2 examples in the plan. Include one valid history entry in a second fixture and an unknown field. Capture original bytes before each operation.

- Confirm loading still yields safe defaults or an empty view as appropriate.
- Demonstrate a failing preservation assertion after saving settings and after appending a valid structured action. Confirm that the test fails for the expected reason.
- Add a case where a newer version changes the type of a known field. A current-model deserialisation failure alone cannot identify corrupt JSON.
- Run the existing corruption, retention and redaction cases unchanged. Explain any intentional contract change before modifying an existing assertion.

## Implement the smallest safe change

Keep file handling in Application and keep WPF types out of portable projects. Prefer an internal read result or equivalent narrow mechanism over changing every store interface. Use one coherent read under the existing store gate for each read-modify-write operation. Preserve cancellation and atomic replacement. Account for the fact that `File.Exists` can return false for reasons other than absence. Avoid unbounded extra reads or copying arbitrary user content into diagnostics.

| Situation | Required behaviour |
| --- | --- |
| Missing file | Allow first use and normal writes. |
| Supported schema | Preserve normalisation, old optional fields, UTC retention rules, current entry cap and redaction. |
| Unsupported schema | Permit safe read fallback. Reject ordinary save, append or rewrite. Verify unchanged bytes and no misleading success. |
| Read denied or transient I/O failure | Keep startup safe. Do not infer an empty writable store. Use a deterministic failure fixture where OS permissions vary. |
| Malformed JSON | Preserve documented recovery, including the existing settings backup convention. Do not create additional retained history copies. |
| Explicit Clear | Distinguish the user's deliberate privacy action from automatic appends. Preserve the existing explicit clear contract and test its success and failure paths. If product policy conflicts, document the narrow decision needed before changing that contract. |
| Failed recording after launch | Return the real launch outcome with `HistorySaved == false`. Never repeat the launch to retry history. |

Check the settings-first retention flow. A failed preference save must not prune history. A failed history update after a successful preference save must not claim pruning succeeded. Keep the existing session-language behaviour. Verify clear, cancellation and concurrent operations release gates and leave no temporary files. Document residual cross-process limitations accurately.

Reuse existing failure states when adequate. If user-visible copy changes, update both English and French resources, accessibility names where relevant and corresponding tests. Update the relevant decision or retention documentation and the current status with actual evidence. Keep historical CI and manual results identifiable.

## Engineering boundaries

- Respect Core, Application, Windows and Desktop responsibilities. Keep nullable checks and warnings-as-errors enabled. Use British English for new documentation.
- No new runtime package, schema bump, broad refactor or unrelated UI redesign without a demonstrated requirement.
- Preserve the standard-user, offline, read-only maintenance model. Do not enable recycling, deletion, automatic scanning, direct uninstall, browser access, telemetry or arbitrary launch targets.
- Use only synthetic fixtures and sanitised output. Never expose real paths, names, credentials, command lines or raw exception text in user-facing diagnostics.
- Leave signing, releases, merges and deployments to separately authorised work. Do not weaken CI, package verification or test assertions.

## Validate

Run these commands at the repository root for the baseline and final portable validation. After edits, rebuild before using `--no-build`. During development, use the focused command first for milestone A and confirm matching tests actually ran.

```bash
dotnet --version
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build --filter "FullyQualifiedName~PersistenceTests|FullyQualifiedName~ActivityRetentionTests"
dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build
git diff --check
```

On Windows, build natively first and run the Windows suite.

```powershell
dotnet test tests/LaptopCare.WindowsTests/LaptopCare.WindowsTests.csproj --configuration Release --no-build
```

Inspect the settings and activity tests, packaged recovery checks and relevant [manual checks](MANUAL_CHECKS.md) for the candidate. On Linux, report Windows-only work as pending unless you have verified results for the same SHA. CI runs on pull requests and pushes to main. Do not claim CI success from a feature-branch push.

## Deliver and stop

Review the complete diff, stage only intended paths and check `git diff --cached --check`. Follow repository checkpoint rules and the current task's Git authorisation. Commit one coherent milestone. When authorised, push to a non-default branch and compare `git rev-parse HEAD` with `git ls-remote --heads origin refs/heads/<branch>` using the actual branch name. Never force-push. If remote persistence is unavailable, state that explicitly and follow the repository's recovery instructions.

Return a short handover with the original failing case, behaviour after the fix, files changed, test commands and counts, pending native checks, branch, base and final SHA, remote verification, working-tree status and rollback considerations. Name the next recommended milestone and stop. Do not automatically start the next change.
