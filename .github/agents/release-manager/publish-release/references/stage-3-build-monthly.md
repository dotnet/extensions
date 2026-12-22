# Stage 3 - Build (Monthly Release)

After the prepare-release playbook is committed and reviewed (Prepare Internal Branch, then Update Dependencies), validate the stage branch before landing it on `internal/release/<major>.<minor>`. The official release build runs on the landed source afterward.

This Stage 3 reference is for the **monthly release**. Servicing releases use [stage-3-build-servicing.md](stage-3-build-servicing.md) instead.

This stage is operational, not file-editing: it pushes existing commits and queues pipelines rather than producing new commits. Because it pushes to the internal remote and can land changes irreversibly, it runs **only on explicit user instruction** and pauses for confirmation before every push, pipeline queue, and land action. It produces no commit of its own.

## Prerequisites

- Load [candidate identity, build/test and retry gates](../../references/candidate-validation.md). A green official badge is not sufficient evidence when tests failed or were disabled.

- The prepare-release playbook is complete, the working tree is clean on `stage-release-<major>.<minor>`, and the approved Stage 0 public baseline SHA is recorded.
- Push access to the internal release repository, and access to run its official build pipeline.

## Resolve the internal remote

The internal remote is distinct from the public GitHub remote (`dotnet`). Resolve it by its URL rather than by name -- the remote name varies between clones (`git remote -v`). It is referred to below as `<internal-remote>`.

## Sub-stage 1 - Run CI on the stage branch

Do this only when the user instructs you to push.

1. Push the stage branch to the internal remote:

   ```
   git push <internal-remote> stage-release-<major>.<minor>
   ```

2. Verify the stage ref/SHA and confirm the test policy. Check for an existing matching run of the official pipeline before requesting queue approval; if none matches, obtain approval and queue one for that ref/SHA and policy. Check actual test/job/log results. Do not land until these gates pass or the user records a specific exception. If it fails, inspect retry safety first; fixes need fresh approved commits.

## Sub-stage 2 - Land on the internal release branch

Land only after the stage-branch pipeline is confirmed successful, and only when the user has chosen an option and confirmed. There are two options.

### Option 1 - Direct push (bypasses PR review)

Only valid once the stage-branch build/test and candidate identity gates pass (or have explicit scoped exceptions), and the user separately approves this destination push:

```
git push <internal-remote> stage-release-<major>.<minor>:internal/release/<major>.<minor>
```

### Option 2 - Internal pull request

- Verify the target ref before opening the PR. If absent, have the human seed `refs/heads/internal/release/<major>.<minor>` at the **approved Stage 0 baseline SHA**, or do so only with separate explicit approval for that exact SHA and destination. Verify the remote ref afterward. Never seed it from current `main`, the stage tip or a PR merge ref.
- If the target exists, verify its approved history from the baseline and that it is an ancestor of the validated stage tip. Stop on divergence rather than resetting the target or silently rebasing the candidate.
- Create a pull request from `stage-release-<major>.<minor>` targeting `internal/release/<major>.<minor>` on the internal remote.
- A PR validation run can build a synthetic merge SHA. Record it as PR evidence only, not as the landed commit or official release build source.
- Before completion, recheck the source/target refs against the approved candidate. Complete with **Rebase and fast-forward** (not Squash) only while the target is still an ancestor of the validated tip. Preserve each sub-stage commit in linear order so each change stays auditable.

If normal completion requires JIT/account elevation, hand it to the human. Never recommend changing repository admin settings or protection rules to work around denied credentials.

## Sub-stage 3 - Run the official build

After the changes land, verify the actual remote `refs/heads/internal/release/<major>.<minor>` SHA and expected landed tree and linear history. Do not substitute the stage tip or a PR validation SHA. If the landed tree differs from the approved candidate, stop and revalidate it rather than reusing earlier evidence.

Confirm the explicit `runTests` policy for the official build. Inspect any automatically triggered run first: reuse it (or wait for it if still in progress) only if the official pipeline, full release ref, actual landed SHA, and effective test policy all match. A green badge alone is not enough, and a run on the seed commit, stage ref, or PR ref does not qualify. If no run matches, obtain separate queue approval for that ref, SHA and policy before queueing; do not duplicate a matching run. Apply the shared test/job/log gates and record run URL/ID/number, BAR ID, results/coverage/exclusions and artifact identities.

## After the stage

This stage produces no repository commit. Once the matching official build is in progress, start **write-release-notes** against its pinned source SHA and save the draft to the session `files/` folder; iterate on it while the build and Stage 4 proceed. Once the official build on `internal/release/<major>.<minor>` succeeds and produces the `PackageArtifacts`, continue with **Stage 4 - Publish and Promote**.
