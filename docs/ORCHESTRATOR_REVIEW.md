# Orchestrator review for LaptopCare

Use this checklist when issuing the [GPT‑6.2 work order](GPT62_WORK_ORDER.md). The worker implements. The orchestrator checks the evidence, tests the candidate independently and gives the worker specific instructions. A Markdown file cannot launch a worker or monitor a branch. Review begins when the worker shares a candidate in the session or provides a reachable branch and SHA.

## Start and verify the handover

1. Confirm the selected milestone and exact starting SHA. Record the clean baseline and pre-existing failures. Assign a single writer to the checkout. During edits, limit review to reading the diff and discussing decisions.
2. On handover, verify the promised commit with the remote ref when available. Run the following in a clean checkout at the candidate. Set `BASE` and `CANDIDATE` to verified full SHAs first. If HEAD differs or local edits exist, reconcile them before claiming a result for the candidate. Never discard work to obtain a clean tree.

```bash
set -eu
test "$(git rev-parse HEAD)" = "${CANDIDATE:?}"
test -z "$(git status --porcelain)"
git merge-base --is-ancestor "${BASE:?}" "$CANDIDATE"
git diff --stat "$BASE" "$CANDIDATE"
git diff --check "$BASE" "$CANDIDATE"
git diff "$BASE" "$CANDIDATE"
```

3. Inspect changes to build targets, tests and scripts before executing them. Verify that every production change has a reason and existing assertions remain meaningful. Check that the supplied tests actually fail on the old behaviour using a test-only checkpoint or an isolated temporary export with the new tests applied. Use disposable fixtures. Keep the shared checkout intact.
4. Run `bash tools/check-improvement.sh persistence` and `bash tools/check-improvement.sh all` yourself. Each invocation restores, builds Release and writes a fresh TRX under ignored `artifacts/`. The helper requires Bash, Python 3 and .NET 10. It uses the managed SDK when present and otherwise uses PATH. Inspect individual cases and skips. Successful execution alone cannot prove every required test ran.
5. Check native Windows evidence for this exact revision. The CI workflow runs on PRs and pushes to main. An isolated branch push has no implied CI result. Keep manual release checks separate from code review.

## Independent challenges for milestone A

| Challenge | What to verify |
| --- | --- |
| Newer schema, incompatible known field before the version property | Version recognition survives changed field types and property order. Routine writes preserve every byte. |
| Missing file versus denied read | First use succeeds. A failed read cannot authorise replacement. Check error propagation into the UI. |
| Malformed current JSON and supported old settings | Existing recovery and defaults remain usable. No extra history backup appears. |
| Append, retention change and explicit Clear | Failed settings save leaves history alone. A successful explicit clear still works. Failure never reports success. |
| Failed recording after opening a tool | One launcher call, original outcome, history marked unsaved, no extra private data. |
| Cancellation, overlapping requests and retry | Store gates release, subsequent operations succeed, and temporary files are cleaned up. Check whether any claimed guarantee extends beyond one process. |

## Respond to the worker

For each finding give an ID, severity, candidate SHA, file and symbol, reproducible input, observed and expected outcomes, and the smallest test that demonstrates resolution. Explain why it matters. Separate optional suggestions from required corrections. Recheck each ID and the whole updated diff on the next SHA.

Use **Changes requested** for unresolved defects, **Evidence pending** for missing required checks, or **Verified for this milestone** with the exact scope of validation. Report the SHA, test counts, native evidence, limitations and next recommendation. Leave merging and publication to the maintainer. Issue the next assignment only when requested, using the corresponding section of the [plan](APP_REVIEW_AND_IMPROVEMENT_PLAN.md) and replacing the persistence-specific cases and filters.
