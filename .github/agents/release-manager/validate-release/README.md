# Validate Release

Confirms a published `dotnet/extensions` release is correct and finalizes it: verify every published
package's exact-version dependencies resolve, verify that published symbols are on the Microsoft
symbol server (msdl) with working Source Link, then reconcile the internal, public, and `main`
branches.

Run this playbook after **publish-release**.

Load/present [the canonical workflow and checkpoint](../references/workflow.md). Prepublication original PDB metadata is Stage 4a; public URL validation must wait for source reachability, so Stage 6a can precede Stage 5b without pretending Stage 5 passed.

- Stage 5 verifies symbols the same day (5a), full Source Link after source and GitHub release publication (5b), and consumer dependency resolution the next day once the `dotnet-public` mirror serves the new versions (5c, last gate before closeout).
- Stage 6 stages reconciliation merges when needed (pushing and PR completion are user-directed). Hand off the verified GitHub draft for human browser publication (write-release-notes) after 5a and as soon as the shipped source is reachable. For monthly releases, 6a's pushed `merge/*` branch makes it reachable with the PR open; do not wait for that PR to merge. Publication precedes 5b and the 6b merge to `main`; it does not wait for 5c.
- Stage 7 handles support-page follow-up based on release type and package novelty; an existing PR with a matching diff completes it, even while open.

For servicing releases prepared directly on public `release/<major>.<minor>`, Stage 6 is often unnecessary because commits were backported from `main` into the release branch up front. In that case, run Stage 5, follow the Stage 7 decision gate (skip if applicable), and run Stage 6 only if the user explicitly asks for additional branch-flow follow-up.

## Stage 5 - Verify Package Dependencies, Source Link, and Symbols

Verify every library TFM's matching msdl PDB, then validate full Source Link source URLs/checksums after the human publishes the GitHub release. Verify clean consumer dependency resolution the next day (`scripts/Test-DependencyResolution.ps1 -Mode Published`). These are sign-off gates, with explicit exceptions recorded as exceptions, not passes. Missing symbols may reflect transport, identity, indexing or channel issues; they do not prove a promotion failed. Bound retries and diagnose the evidence.

Read and follow [references/stage-5-verify-source-link.md](references/stage-5-verify-source-link.md).

## Stage 6 - Reconcile Branches

Create the protected public `release/<major>.<minor>` branch at the same baseline SHA used to snap `internal/release/<major>.<minor>` (Sub-stage 0). Then open one public PR into it from `merge/<major>.<minor>`: the internal release branch's commits fast-forwarded unchanged through the official build source SHA, plus one cleanup commit reverting the internal-only infrastructure. The PR lands as a merge commit, so the shipped SHA stays in public history unchanged. Never `--no-ff`-merge, rebase, squash or cherry-pick that chain. Stage it locally at the baseline as soon as the official build source SHA is final. Finally, merge the public branch into `main`, reverting the stable-versioning flip. Each merge lands as a merge commit (never squashed); the agent stages the merges and shows the diff, but pushing and completing the merge-commit PRs (which need elevation) are user-directed.

Read and follow [references/stage-6-reconcile-branches.md](references/stage-6-reconcile-branches.md).

## Stage 7 - Confirm the Support-Page Update

Stage 7 is conditional:

- **Monthly releases**: the support page is maintained by a partner team; review their PR and confirm completeness.
- **Servicing releases that only service existing packages**: Stage 7 can be skipped.
- **Servicing releases that introduce newly shipped packages**: the release manager must author and submit the `dotnet/website` PR that adds those packages to the support page.

Stage 7 is complete once a support-page PR exists, whether we or the website team opened it, and its diff matches the release (version and dates). Record its URL in the ledger. Merging and deploying it is the website team's job; an open PR does not block release wrap-up, and do not wait for the live page.
Read and follow [references/stage-7-support-page.md](references/stage-7-support-page.md).

## Done

Close out only after required work is completed or has explicit recorded exceptions; list those exceptions instead of claiming full validation. Classify every failure found after publication under [post-publication findings](../references/workflow.md#post-publication-findings): blocking findings stop the release for immediate investigation and a likely fix-forward patch release; non-blocking findings become GitHub issues for the next release and are linked in the closeout report.
