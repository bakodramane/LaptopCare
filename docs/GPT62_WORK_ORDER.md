# GPT‑6.2 implementation brief

Copy the section below into a GPT‑6.2 coding session with this repository attached. The orchestrator owns review, follow-up instructions and progression through the [improvement plan](APP_REVIEW_AND_IMPROVEMENT_PLAN.md).

## Prompt for GPT‑6.2

You are the implementation engineer for LaptopCare. I am the orchestrator and will review your patch independently. Your assignment is **milestone A only**. Protect settings and activity from silent replacement when an older app encounters newer data. Work on the actual repository, write the regression tests and implement the fix. Keep the change small enough to review in one PR.

Follow [the implementation instructions](IMPROVEMENT_AGENT_PROMPT.md) and `instructions/AGENTS.md`. The plan was merged in PR #39. Record the full current base SHA and confirm the review documents are present before editing. Use the existing isolated checkout on a dedicated non-default branch. Preserve other work. If the branch contains this setup ahead of main, retain it and identify that base in the handover.

1. **Establish evidence.** Run `bash tools/check-improvement.sh all` from the root. Recreate both schema 2 examples in temporary test fixtures. Add a future payload with a known property of an incompatible type, plus a non-empty history fixture. Run `bash tools/check-improvement.sh persistence` before the fix. Capture the precise failing assertions and explain what the real stores wrote. Send me the test names, expected behaviour and proposed write policy. Continue within the agreed scope while I review.
2. **Implement.** Distinguish missing, readable current, corrupt, unsupported and unreadable files before replacing data. Preserve default startup, explicit Clear, genuine corruption recovery, retention ordering, cancellation, redaction and atomic writes. Demonstrate that failed history recording cannot change or repeat a Windows handoff. Keep the existing schema. If supporting a case would require changing user-visible privacy policy or retaining additional history, isolate that decision for me and continue the independent cases.
3. **Prove the result.** Run the focused command again, then the full command. Check the complete diff against the base SHA. Include the relevant Windows tests when available. Describe remaining native checks precisely. Avoid appending real user data, absolute paths or raw logs to the repository.
4. **Hand off.** Commit only the milestone files on the task branch. Follow the repository's authorised checkpoint process. Give me the review packet below. Wait for my findings before starting any other milestone. Do not merge, release, sign or change CI policy.

### Review packet

- Base and candidate SHAs, branch, remote verification and working-tree status.
- Changed files and the reason each one belongs in this patch.
- A table mapping each write path to its pre-fix failure, test name and post-fix result. Distinguish tested behaviour from source inspection.
- Exact commands, actual pass/fail/skip counts, Windows CI evidence for this SHA or pending checks, residual risks and rollback advice.

For a revision, address my numbered findings against the reviewed SHA. Keep unrelated work out of the diff. Return a new commit, identify each resolution and rerun affected checks. If you disagree with a finding, provide a concrete counterexample or test.
