# Release workflow and guided checkpoints

This is the canonical navigation and approval contract for all four playbooks. Load it at session start, including resumed/status sessions, before the selected playbook README. Present this diagram to the user (not merely a link), mark the active node in the accompanying checkpoint, and redisplay the relevant path at meaningful stage/gate changes. Load only the current stage's detailed reference. An explanation/status request remains read-only.

```mermaid
flowchart TD
    Start["Confirm track, month, versions, scope and identities"] --> Track{Track}
    Track -->|Monthly| M0["0: Capture and approve original public main SHA; prepare on unprotected stage branch"]
    M0 --> M1["1a: Internal infrastructure preparation"]
    M1 --> MV["1b: Manual product version bump; separate approved commit"]
    MV --> M2["2: Validate BAR builds for supported lines; 10 canonical, 11 overlay; 8/9 frozen"]
    M2 --> M3["3: Stage CI, internal landing, official build; test-policy gate"]
    Track -->|Servicing| S1["1-2: Existing release branch; approve patch bump and backports"]
    S1 --> S3["3: Merge prep PR, verify mirror SHA, official build; test-policy gate"]
    M3 -->|Official run in progress| Notes["Notes: draft locally and iterate with the user"]
    S3 -->|Official run in progress| Notes
    M3 -->|Official run passes| Pre["4a: Freeze artifact manifest; dependency closure; original Portable PDB metadata"]
    S3 -->|Official run passes| Pre
    Pre --> Dry["4b: Approved validate-only publishing pipeline run"]
    Dry --> Upstream["Required upstream .NET SDK package versions listed on nuget.org website"]
    Upstream --> Deps["Test-DependencyResolution.ps1 prepublication run exits 0 (staged artifacts + dotnet-public)"]
    Deps --> Gate{Explicit publish approval}
    Gate -->|Approved candidate only| Pub["4b: Queue real publishing run; publishing service release approval; verify exact listings via web; verify/promote BAR channel"]
    Pub --> Released["4b: Human runs darc update-build --id BAR-ID --released after publication and channel are confirmed; verify released: true"]
    Released --> Verify["5a: msdl symbol identity/metadata checks (same day, after channel assignment)"]
    Verify --> Reconcile{Monthly reconciliation needed?}
    Reconcile -->|Yes| R6["6a: Create protected public release branch at approved baseline; push unchanged shipped chain plus one cleanup commit; open merge-commit PR"]
    Reconcile -->|No| Tag["Tag/release gate: verify source SHA and notes against final manifest; prepare GitHub draft"]
    R6 --> Tag
    Notes --> Tag
    Tag --> Browser["Human publishes draft in browser; agent verifies tag and release"]
    Browser --> URLs["5b: Full public source URL and checksum validation"]
    R6 --> Landed["Human completes 6a PR as a merge commit"]
    Landed --> Main
    URLs -->|Monthly| Main["6b: Actual release PR merge to main; unstable versioning"]
    URLs -->|Servicing| S7["7: Support-page PR exists (ours or website team's) with a matching diff; merge/deploy owned by website team"]
    Main --> S7
    S7 --> Restore["5c: Next day: Test-DependencyResolution.ps1 -Mode Published via dotnet-public mirror"]
    Restore --> Done["Closeout: passed checks, explicit exceptions and filed post-publication issues; no hidden pending work"]
```

The arrows describe dependencies, not implicit approvals. Stage 4a's metadata gate precedes immutable publication; full source URL validation follows public source reachability (6a for monthly releases). Start [write-release-notes](../write-release-notes/README.md) once scope is chosen and the official build from the release branch is in progress. Save the draft to the session `files/` folder (never the repository) and iterate with the user through Stages 3-5. Once the official build source SHA is publicly reachable, prepare and verify the GitHub draft for the human to publish in the browser. For monthly releases, hand it off as soon as the 6a `merge/*` branch is pushed and its PR is open; the PR merge gates 6b, not publication or 5b. Verify the published tag and release before the 5b Source Link check and the 6b merge to `main`. A 5b failure is a [post-publication finding](#post-publication-findings), not a reason to retag. Tag/release and 6b may proceed while 5c is pending; that is not validation sign-off.

The `dotnet-public` mirror does not serve newly published versions until roughly a day after publication (11.1.0: 0/54 exact versions restorable about 2.5 hours after the publishing run succeeded; every failure was NU1102 with older versions found). Do not block same-day work on it: run 5a, 6a, tag and GitHub release, 5b, 6b and Stage 7 first, then run the 5c consumer restore the next day as the last gate before closeout. Stage 7 needs only an existing support-page PR with a matching diff; an open `dotnet/website` PR does not block closeout because the website team owns its merge and deployment. A same-day restore attempt is optional evidence; record its NU1102s as `waiting`, not failed. 5c failures other than exact-candidate NU1102 after the delay are real findings even though the tag already exists; handle them as [post-publication findings](#post-publication-findings).

### Post-publication findings

Once any package is published to nuget.org, the release cannot be revised in place. Classify every subsequent failed check or defect (5a, 5b, 5c, listing, GitHub release, support page or customer report) before continuing:

- **Blocking:** customers cannot use the release as published, for example partial publication (some manifest packages missing or unlisted), packages that cannot be restored because a required dependency was never published, or broken/corrupt packages. Stop remaining release steps, tell the user immediately, and investigate the root cause. Expect to fix forward with a patch release (the [servicing flow](../prepare-release/references/stages-1-2-servicing-branch.md)); never unlist, overwrite or retag as a substitute, and do not close out while the fix-forward plan is undecided.
- **Non-blocking:** the release is usable but something is wrong or degraded, for example symbols or Source Link not resolving for some assets after a bounded recheck window, documentation or release-note errors, or process/tooling failures. After the user approves the exact title/body, file an issue in the public repository using the authorized GitHub account. Include the release version, check/stage, affected packages/assets, public or sanitized evidence and what was ruled out. Link the issue in the closeout report.

Expected propagation lag (mirror NU1102 before the ~1-day delay, msdl 404s within the recheck window) is `waiting`, not a finding. When classification is unclear, treat the finding as blocking until the user decides.

Required upstream publication is a hard prerequisite, not waivable validation: follow the
[website-listing gate](package-scope-and-dependency-validation.md#upstream-publication-gate).
Representative monitoring and validate-only runs may proceed while waiting, but do not request
real-publication approval or queue a real run until the complete required upstream listing check passes.
After it passes, the scripted [dependency-resolution gate](package-scope-and-dependency-validation.md#dependency-resolution)
must exit `0` for the unchanged manifest; an exit `2` (unknown) is not a pass.

## Checkpoint and approvals

At start, stage changes, gates, and blockers, show a compact checkpoint:

| Field | Required content |
|---|---|
| CURRENT | Track, stage/node and substep; distinguish implemented, validated, reviewed, committed, pushed |
| Completed / remaining | Evidence-backed steps; `passed`, `failed`, `not-run`, `waiting`, `deferred`, `waived`, `not-applicable` are distinct |
| Identity | Release month/version, public baseline SHA, candidate source SHA, AzDO/BAR IDs, manifest hash as available |
| Exact next action | Concrete safe action now, or one named approval with operation/ref/SHA/destination |
| Owner / run location | Agent or human, owning session/worktree/path/branch; privileged work runs in the human terminal |
| Blockers | Actual failed prerequisite, permission prompt, or dependency still running; do not call waiting complete |

Maintain a compact approval/evidence ledger in session SQL or a retained session artifact, not in release source. Each entry records operation, user decision, scope, refs/SHAs, build/manifest identities, evidence, timestamp, owner, and status. A defer/waiver records the precise failed or unrun check, reason, risk, owner and revisit/closeout decision; never relabel it `passed`. Revalidate identities after reboot/resume or scope changes. Changed source/dependencies/package scope invalidate the candidate build/manifest and dependent approvals; build new evidence, do not reuse an old green run.

Name gates: **target/baseline**, **commit**, **push**, **queue/test policy**, **land/merge**, **artifact manifest/metadata**, **upstream publication**, **publish**, **promote**, **BAR released**, **validation exception**, **tag/release**. Approval is specific to the named operation and captured identity. Natural affirmative replies such as "yes", "proceed" or "continue" **do approve** one clearly presented pending named gate whose identity and scope are known and unchanged; no magic phrase or repeated confirmation is required. For example, after "Push `stage-release-10.11` at `<full-sha>` to the verified internal remote's `refs/heads/stage-release-10.11`?", "proceed" approves that push alone, not a pipeline queue. Generic continuation without such a gate, an autopilot completion reminder, silence, or "user unavailable" is not approval for a mutation. If multiple gates are pending, clarify which operation is approved rather than extending an ambiguous reply to all of them. Do not repeatedly ask for scope already approved and unchanged. Continue concrete read-only checks and authorized preparation proactively, then stop at the next unapproved gate. Always commit, report the resulting SHA, and wait for a separate explicit push instruction. No stage auto-commits.

Release-owned commits intended for public history retain the Copilot co-author and omit `Copilot-Session`; propagate this policy to any release-owned child and inspect all outgoing commit messages before push. This policy does not apply to unrelated agent-maintenance work. Never amend, force-push, squash, change repository rules, or bypass denied permissions to advance.

## Ownership, handoffs and waits

Before a handoff or mutation, capture the owning session, absolute worktree path, branch, exact HEAD SHA, destination URL/ref and PR base. Resolve remotes by URL. Prefer `git -C "<owning-worktree>" ...`; immediately before push compare that worktree's HEAD, branch, outgoing commits/diff and destination to the approval. A parent worktree is not interchangeable with a cleaned child. Do not switch/mutate another session's branches, delete user work, or automatically archive persistent child work.

Preflight any child's mode and permissions before delegation. A running child, pending interactive approval, retry in progress, and denied permission are different states. Allow normal interactive approval/retry, never bypass a denial. Do not report completion or a final blocker while required work is still running. A shell's "completed successfully" is not proof of its build/test result.

For propagation/mirroring/build monitoring, pin identities and agree a bounded window (default: three checks over 30 minutes for availability, then stop and reassess; long builds and [Stage 4 public listing checks](../publish-release/references/stage-4-publish-and-promote.md) have their own windows). Record last observation and exact resume command; emit updates only on meaningful changes. On expiry, recheck intended release/version/month, source/build, transport and policy before proposing another bounded window. Do not poll dozens of wrong versions indefinitely or restart mutations because a watcher failed. Persist state for pauses/reboots without leaving an unowned long-lived monitor.
