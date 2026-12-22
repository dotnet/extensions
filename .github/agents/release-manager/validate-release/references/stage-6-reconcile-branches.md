# Stage 6 - Reconcile Branches

After recording Stage 5a's same-day msdl metadata results, make the cleaned source history publicly reachable. Then the human can publish the GitHub draft, Stage 5b can verify full Source Link URLs/checksums, and Stage 6b can reconcile the actual public release PR merge into `main`. Follow [the canonical dependencies](../../references/workflow.md); neither public URL validation nor the next-day consumer restore gates 6a.

This stage is designed for the **monthly release**. For servicing releases prepared directly on public `release/<major>.<minor>`, Stage 6 is usually skipped unless the user explicitly asks for additional branch-flow reconciliation.

The agent stages work on owned `merge/*` branches (Sub-stage 1: a fast-forward to the official build source SHA plus a cleanup commit; Sub-stage 2: a merge into `main`), applies cleanup and shows the diff **before** requesting commit approval. Commit, report SHA, then wait for separate push instructions. PR completion is separately human-gated; use authorized merge-commit permissions/elevation, never change repository settings or bypass rules. Each merge PR lands as a merge commit, never squashed.

Run each sub-stage only when the user instructs it. Sub-stage 1 depends on Sub-stage 0's branch being verified. Tagging and the GitHub release follow as soon as Sub-stage 1's branch is pushed and its PR is open (not merged). Sub-stage 2 depends on Sub-stage 1's PR having already merged into the public release branch.

## Prerequisites

- Stage 4 complete: packages published and the release is public.
- The original public baseline SHA captured and approved in Stage 0 is verified. Pin the official shipped SHA, not later internal HEAD.
- A clone with the public GitHub remote (referred to here as `dotnet`) and up-to-date `internal/release/<major>.<minor>` and `main` branches (and `release/<major>.<minor>` if it already exists). Fetch them first.

## Shape of the public release branch

The public release branch and the internal release branch share one base: the **approved Stage 0 baseline SHA** (the public `main` commit used to snap `internal/release/<major>.<minor>`). The public branch is created at that same SHA, and a single public PR into it then carries:

1. **Everything included in the internal release branch:** every commit from the baseline to the official build source SHA (internal prep, version bump, dependency updates and any internal fixes), unchanged and in order.
2. **The additional post-release changes for the public branch:** one new commit on top that reverts the internal-only infrastructure hunks to the baseline, plus any other changes the user explicitly approves for the public branch.

**Required history shape (non-negotiable).** The official build source SHA is what every shipped nuspec, PDB Source Link URL, the tag and the GitHub release point at, so it must be preserved **as-is** in public history. Build `merge/<major>.<minor>` as a linear chain: fast-forward from the baseline to the official build source SHA, then add one cleanup commit. The PR then lands in `release/<major>.<minor>` as a **merge commit**, which embeds that linear chain (with the official build source SHA intact) behind a single merge.

```
release/<major>.<minor>: <baseline> ───────────────────────────────────────────── M (PR merge commit)
                             └─ <internal prep> ─ ... ─ <official-build-source-sha> ─ <public cleanup> ┘
```

Never:
- create a local `git merge --no-ff` of the official build source SHA on `merge/*`, because that hides the cleanup inside a merge commit and stacks a second merge under the PR's;
- rebase, cherry-pick, amend, squash or otherwise rewrite the internal commits, because that changes the shipped SHA;
- squash or rebase-merge the PR.

If the baseline is not an ancestor of the official build source SHA, or the fast-forward is refused, stop and ask; do not fall back to another shape.

Because the chain starts at the baseline SHA, stage it locally as soon as the official build source SHA is final, without waiting for the public branch to exist. Use a dedicated worktree on `merge/<major>.<minor>` created at the baseline SHA, so the review is ready before the branch-creation approval. Creating the branch and staging the cleanup are separate approvals; staging needs no public action.

## Sub-stage 0 - Create the protected public release branch

The protected public `release/<major>.<minor>` branch is intentionally not created during preparation. Create it after Stage 4 is complete and the Stage 5a results are recorded, at the **captured Stage 0 baseline SHA** (the same SHA `internal/release/<major>.<minor>` was created from) -- never from today's `main`, from internal HEAD or from the official build source SHA.

- If it already exists, verify that it points at (or descends only through approved release history from) the captured baseline rather than resetting it.
- Obtain explicit approval to create it at that exact SHA. Protected branch creation normally requires the human's account elevation/JIT; explain this before the handoff. Provide an exact SHA/destination command for a normal authorized push (`git push <public-remote> <baseline-sha>:refs/heads/release/<major>.<minor>`).
- Effective GitHub credentials can still be rejected after authorization: hand elevation/push back to the human concisely. Never change protection rules, force-push, or escalate/bypass permissions.
- Verify the remote ref with `git ls-remote` before continuing; do not proceed as if the branch exists until verified.

## Sub-stage 1 - Merge internal release branch into the public release branch

Carry the version bumps and internal product changes out to the public `release/<major>.<minor>` branch while discarding the internal-only infrastructure changes (the Stage 1 prep). This sub-stage's local staging and review may run before Sub-stage 0; only the push and PR wait for the verified public branch.

1. Create the merge branch at the Stage 0 baseline SHA in a dedicated worktree (do not use a `release/` prefix -- it is protected). Confirm the baseline is an ancestor of the official build source SHA, and list `git log --first-parent <baseline-sha>..<official-build-source-sha>` so every internal commit is accounted for:

   ```
   git merge-base --is-ancestor <baseline-sha> <official-build-source-sha>
   git worktree add -b merge/<major>.<minor> <worktree-path> <baseline-sha>
   ```

   If the public branch already exists, verify it still points at the baseline (or only approved release history from it) and use its head instead.

2. Fast-forward to the official build source SHA (never `--no-ff`), and confirm `git log --oneline <baseline-sha>..HEAD` lists exactly the internal release commits ending at that SHA:

   ```
   git merge --ff-only <official-build-source-sha>
   ```

3. Derive the **complete** internal-only file/hunk list from actual prep commits and captured baseline blobs, then review it. It can include `RestoreAndBuild.yml`, not only `BuildAndTest.yml`. Restore only internal infrastructure/auth/private-feed hunks to the original public baseline; preserve approved product/dependency/version changes in shared files. A hardcoded restore list or "keep everything else" is insufficient. Preserve unrelated user edits. When `git log <baseline-sha>..<official-build-source-sha> -- <file>` shows a file was touched only by internal prep, plus Stage 2's `darc-int-*` feeds in `NuGet.config`, restore the whole file from the baseline (`git checkout <baseline-sha> -- <files>`). For 11.1.0 that was `NuGet.config`, `Directory.Build.props`, `azure-pipelines.yml`, `eng/pipelines/templates/BuildAndTest.yml` and `eng/pipelines/templates/RestoreAndBuild.yml`. `eng/Versions.props` keeps its stabilization flip on the public release branch.

4. Compare the **whole public tree** to the shipped source tree and captured public baseline. Account for every difference: only reviewed infrastructure exclusions and intended product/dependency/version content may remain. Scan the public tree for private feed/auth/infrastructure leakage. `dnceng/internal/_git/...` `<Uri>` entries in `eng/Version.Details.xml` are standard darc source metadata already present on public branches; compare their count with the baseline rather than treating them as leaks. `darc-int-*` package sources must not remain in the public tree. Also review the outgoing commits: a cleanup commit does not hide earlier content. Stop before pushing if the preserved commits expose secrets or other confidential data; do not rewrite the shipped SHA to work around it. Neither the cleanup commit nor the PR merge commit is the release tag target.

5. Compare against the last five releases to check for anomalies vs. consistency. Look at the corresponding merge PRs from the previous five monthly releases (their titles vary -- e.g. "Merge published release into release/X.Y", "Merging internal changes into the release/X.Y branch", "Merge internal changes from X.Y"). Find them and list their changed files with `gh`:

   ```
   gh pr list --repo dotnet/extensions --base release/<earlier>.<minor> --state merged --json number,title
   gh pr view <number> --repo dotnet/extensions --json files
   ```

   Compare the PR's cumulative file set (`git diff --cached --stat <baseline-sha>`) against them; the staged cleanup alone (`git diff --cached --stat`) should contain only the restored internal-only files. Earlier releases may have used a different history shape; compare file sets only, not history shape, and flag anomalies to the user before committing:
   - `eng/Version.Details.xml` and `eng/Versions.props` appear in every release and must be here too (including the stabilization flip).
   - Internal-only infrastructure/auth hunks must be absent, including whichever pipeline templates were actually edited. Whole-file exclusions must not erase approved dependency/feed cleanup.
   - Tooling files such as `.github/agents/**` and `.github/skills/**` are excluded by recent releases -- flag if present.
   - The remaining files should be version bumps plus intentional product/test backports. Flag anything unexpected: an unusually large or empty change set, missing versioning, leaked infrastructure, or files no prior release touched.

6. Review the staged cleanup diff: it should only restore internal-only infrastructure to the baseline. The cumulative diff from the baseline should be version bumps plus product/dependency changes with **no** infrastructure changes. Then commit the cleanup as a normal (non-merge) commit:

   ```
   git commit -m "Revert internal release infrastructure for public release branch"
   ```

   Verify before handoff: `git merge-base --is-ancestor <official-build-source-sha> HEAD` succeeds, `HEAD^` is the official build source SHA, and `git rev-list --merges <baseline-sha>..HEAD` is empty.

7. Pushing (user-directed) to the URL-resolved public remote and opening the PR into `release/<major>.<minor>` -- title "Merge published release into release/<major>.<minor>", label `DO-NOT-SQUASH`, description "Merge using a merge commit. Do not squash or rebase; the official build source SHA `<sha>` must remain in public history unchanged." Do not enable auto-merge (squash). After it merges, confirm the PR merge commit's second parent chain contains the official build source SHA. The human completes it using authorized elevation/permissions.

Before handoff, name owning session/worktree/path, branch, SHA, destination URL/ref and PR base; perform the workflow's prepush identity checks in that exact worktree. As soon as `merge/<major>.<minor>` is pushed and the PR is open, verify the official build source commit is publicly reachable (for example `gh api repos/dotnet/extensions/commits/<sha>`). Use **write-release-notes** to verify and hand off the draft for human browser publication, then verify the published tag and release before running Stage 5b. **Do not wait for the PR to merge** before handing off the draft; the PR merge only gates Sub-stage 2.

## Sub-stage 2 - Merge the public release branch into main

Do this only after Sub-stage 1's PR has merged into `release/<major>.<minor>`, the tag and GitHub release are verified, and Stage 5b results are recorded with no unresolved blocking finding. It reverts the stable-versioning flip so `main` does not produce stable/release versions.

Speculative preparation is allowed, but fetch and rebuild/refresh against the **actual release PR merge commit** before committing. Never substitute a local speculative merge SHA or later unshipped branch HEAD for that merge.

1. Fetch, then from `main` create the merge branch:

   ```
   git switch main
   git switch -c merge/<major>.<minor>-to-main
   ```

2. Stage the merge without committing:

   ```
   git merge --no-ff --no-commit <actual-release-pr-merge-sha>
   ```

3. In `eng/Versions.props`, revert only the package-stabilization change (keep all version numbers and all `eng/Version.Details.xml` changes):
   - Set `StabilizePackageVersion` back to `false`.
   - Set `DotNetFinalVersionKind` back to empty (`<DotNetFinalVersionKind />`).
   - `git add eng/Versions.props`.

4. Review the staged diff, then commit:

   ```
   git commit -m "Merge release/<major>.<minor> into main"
   ```

5. Pushing (user-directed) to `dotnet` and opening the PR into `main` -- title "Merge release/<major>.<minor> into main", label `DO-NOT-SQUASH`, description "Merge using a merge commit. Do not squash." Do not enable auto-merge (squash). The user completes the PR.

## After the stage

This stage prepares the public cleanup and `main` reconciliation commits; pushes and PR completion are separately gated. The human publishes the verified GitHub draft between Sub-stages 1 and 2. Next, confirm the support-page listing (Stage 7).
