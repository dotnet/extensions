# Stage 4 - Publish and Promote

After Stage 3 produces the official release build (`PackageArtifacts`), publish the packages to nuget.org, ensure that build is assigned to the public channel so symbols publish to the Microsoft symbol server (msdl), and mark the build as released in the Build Asset Registry (BAR).

This stage is shared by both tracks:

- **Monthly release**: Stage 3 official release build comes from the approved monthly release branch.
- **Servicing release**: Stage 3 official release build comes from public `release/<major>.<minor>`.

This stage is operational and produces no commit. Publishing and channel promotion are **irreversible**: publishing is human-gated (the agent prepares and reviews the package set and the NuGet publishing pipeline parameters, never runs `dotnet nuget push` and never handles API keys), and the channel promotion runs only after the user confirms. Marking the BAR build released is a required human-run step that happens only after publication and channel assignment are confirmed. Verifying that the published symbols actually landed on msdl is the next playbook -- **validate-release**.

## Prerequisites

- Apply [candidate/artifact/metadata and BAR schema gates](../../references/candidate-validation.md). Stage 4a is required before irreversible publication; full URL validation waits for public source.

- Stage 3 is complete: the official release build succeeded and produced the `PackageArtifacts`.
- For the channel promotion and the BAR released flag: the `darc` CLI, authenticated to the Build Asset Registry (BAR).

For servicing releases, also require the merged servicing-prep PR description for selected roots and
the approved artifact-derived closure from Stage 3.

## Execution context check

Before running artifact/publish operations, confirm whether this session can access AzDO/BAR with the
required auth context. If access is limited in-session, switch to a terminal handoff flow: provide
exact commands for the user to run outside the session, then continue based on their output.

## Sub-stage 1 - Prepare and publish packages (NuGet publishing pipeline)

Packages are published by queuing the **`extensions-nuget-release`** pipeline. It reads the named packages from the selected official build, validates them (release branch, build result, exact name match, NuGet author signature) and publishes them to nuget.org through the Engineering Security and Release Platform (ESRP). `extensions-nuget-test` is the sandbox counterpart; it is **never** used for a release. Resolve and verify the release definition ID by name in the authorized AzDO project before requesting a queue approval; do not assume an ID or use the sandbox as a fallback.

Ground rules:

- **No API keys, no `dotnet nuget push`, no direct nuget.org access.** The agent never pushes packages or handles keys, and cannot call the nuget.org API or download/upload packages there. Publication happens only through the pipeline.
- **One path per version.** A version published by the pipeline must never also be pushed with an API key (before, during or after a run).
- **Upstream packages first.** Complete the hard
  [upstream website-listing gate](../../references/package-scope-and-dependency-validation.md#upstream-publication-gate)
  before requesting approval for a real run, and recheck before queueing it. Required .NET SDK
  dependencies must already be published; internal feeds and a successful dry run are not evidence
  of public availability. Representative monitoring is only an early signal; verify all required
  upstream package/version listings before passing the gate. This prerequisite cannot be waived.
- **Dependencies resolve before publishing.** After the upstream gate passes, the prepublication
  `Test-DependencyResolution.ps1` run must exit `0` for the unchanged manifest before requesting
  real-run approval.
- **Allowed sources.** The official build must come from the approved release branch. Builds from `main` or any other branch are rejected.
- **The human gate is the publishing service's release approval.** The pipeline has no manual approval step of its own; queuing it with `validateOnly=false` starts a real publication that waits for the release approval. Never queue a real run without the user's explicit publication approval.
- **Never requeue published files.** ESRP rejects versions that already exist, so a partially successful run cannot be rerun with the same list (see Recovery below).

Steps:

1. Inspect artifact `resource.type`, then download/extract matching official `PackageArtifacts` with the appropriate PipelineArtifact or authenticated Container ZIP mechanism (local inspection only; the pipeline reads the artifacts from the build itself).
   - If in-session artifact download/auth fails, hand off this step to the user's terminal and ask them to return the local extracted package folder path.
2. Build and obtain approval for the artifact-derived manifest by following [package scope and dependency validation](../../references/package-scope-and-dependency-validation.md). Treat any required non-public dependency as a blocking packaging error. Exclude non-shipping transport packages and:
   - `Microsoft.Agents.AI.ProjectTemplates` is published separately, outside this release process. Exclude it from this pipeline's manifest and package list.
   - Any `*.symbols.nupkg` (the pipeline rejects symbols packages; symbols reach msdl through the channel promotion in Sub-stage 2).
3. Inventory the dependency closure and validate all selected library TFMs' **original** Portable PDB identity/checksum, usable nonempty Source Link mappings and coverage as required by the candidate gate. Record results and source artifact; publication approval is tied to source/build/BAR/manifest hashes. The dependency restore for real publication is a separate gate in step 6.
4. Compose the pipeline parameters from the approved manifest:
   - `extensionsBuildId`: the official build ID (`extensions-ci-official`) the manifest came from.
   - `packages`: a semicolon-separated list of exact file names `<id>.<version>.nupkg` (no paths, wildcards, or duplicates), one per approved package. Every name must match exactly one package in the official build.
   - `validateOnly`: `true` for the dry run, `false` for the real run.
   Present the full parameter set and its package count against the manifest.
5. **Dry run.** After explicit approval, hand off (or, if the user directs, queue) a `validateOnly=true` run of `extensions-nuget-release`:

   ```powershell
   az pipelines run --id <verified-release-definition-id> `
     --parameters extensionsBuildId=<build-id> validateOnly=true "packages=<file1>;<file2>;..."
   ```

   Quote the `packages=...` argument (`;` separates statements in PowerShell and bash). Poll with `az pipelines runs show --id <run-id>` using bounded waits. The run must end `succeeded`, and the log of its validation step must list **exactly** the manifest's packages with none left out; anything else blocks the real run.
6. **Real run.** First require passed upstream website-listing evidence for the unchanged candidate,
   then a passing (exit `0`) prepublication run of
   [`Test-DependencyResolution.ps1`](../../references/package-scope-and-dependency-validation.md#dependency-resolution)
   against the same manifest and extracted packages, run **after** the listing gate passes.
   If the mirror still lacks listed upstream versions, keep the gate open and recheck within a bounded window.
   Then obtain a separate explicit publication approval for the **same** build ID and package list.
   Recheck that evidence before queueing the same command with `validateOnly=false`. The run requests the ESRP release approval (the user coordinates it); the ESRP release waits up to about 6 hours for its scan and approval, and the run ends when the ESRP release does. Monitor with bounded waits. A `succeeded` run means the ESRP release completed, not that packages are listed: the pipeline has no post-publish verification.
7. **Monitor public listings after the real run succeeds.** Start with the entire approved manifest. Use the nuget.org website only (browser or headless HTTP `GET` of `https://www.nuget.org/packages/<id>/<version>`). Confirm the exact ID/version and expected owner, with no fallback or not-indexed notice. Track indexed, not yet indexed, missing/fallback, and unknown (such as transport errors) separately. Pace requests and back off on HTTP 429; rate limits are not missing packages.
   - Check promptly after success, then recheck pending pairs roughly every 10 minutes within an initial one-hour window measured from pipeline completion. For 11.1.0, the first sweep found 50 of 54 indexed, three not yet indexed, and one 404; all 54 were confirmed indexed at the recheck about 50 minutes after pipeline success. Use this as a planning observation, not an SLA.
   - Keep this gate open until every approved pair is confirmed indexed. If the window expires, record the pending pairs, reassess, and agree on another bounded window or hand off the pending checks. Only record the **final published manifest** for validate-release and notes after the full set passes. Website indexing does not establish mirror availability or consumer restore; verify those separately in Stage 5.

### Recovery

If a real run fails or there is evidence of a per-package publishing failure, do not rerun it unchanged. Partial listings after a successful run are not by themselves evidence of failure; continue the checks in step 7. For confirmed failures, determine which exact versions already published, then, after fresh approval, queue `extensions-nuget-release` again with **only the remaining files** in `packages` -- `validateOnly=true` first, then the real run. A failure that occurs only at the ESRP stage (for example a policy rejection of a package ID) can leave other packages already published.

### Terminal handoff expectation

When handing off pipeline queuing or monitoring, provide copy/paste-ready parameters (or the REST body) and ask the user to report:

- the dry-run and real-run URLs and results,
- the ESRP approval outcome,
- any per-package failures.

Track pipeline validation, ESRP approval, publication, exact web listing, quarantine release, `dotnet-public` mirror availability, consumer restore and symbols as separate states. Mirror availability may lag by policy even after all exact listings are public; do not requeue publication or poll indefinitely. Use the Stage 4 listing window above and the canonical bounded monitoring guidance for other waits. If the user explicitly waives/defers postpublish restore, record that exception rather than passing the check.

## Sub-stage 2 - Ensure the official release build is on the public channel

Determine whether manual promotion is required:

- **Monthly release builds** may require manual promotion to the public `.NET <major>` channel.
- **Servicing builds from public `release/<major>.<minor>`** are typically auto-assigned to `.NET <major>` already; verify before attempting promotion.

1. Identify the official release build's **BAR id** and confirm its commit matches the `repository/commit` embedded in a published `.nuspec`.
2. Find the public channel id: `darc get-channels` -> the entry named exactly `.NET <major>` (no `Internal`/`Eng`/`Private`/`Workload` suffix).
3. Check current channel assignment with `darc get-build --id <bar-id>`:
   - If `.NET <major>` is already present, record that and skip manual promotion.
   - If `.NET <major>` is absent, promote with `darc add-build-to-channel --id <bar-id> --channel ".NET <major>"` **only after explicit user confirmation**.
4. If promotion was required, wait for it to complete, then confirm `.NET <major>` appears in `darc get-build --id <bar-id>`.

Use the shared BAR schema normalization (channels may be strings; `get-channels` may be wrapped). A monitor/schema failure after successful promotion calls for a read-only state check, not another promotion. Inspect child vs parent run/artifact idempotence before any retry; no blind `PublishAssets` replay or artifact deletion.

## Sub-stage 3 - Mark the BAR build as released

This step is **required** for every monthly and servicing release. Marking the official release build as released in BAR records which build shipped and positions future releases to start directly from a BAR ID.

Never mark a build released before publication is confirmed. All of these must hold for the same BAR ID:

- the real publishing run succeeded and every approved package/version is confirmed listed on the nuget.org website (Sub-stage 1, step 7);
- `.NET <major>` channel assignment is confirmed (Sub-stage 2);
- the BAR ID's commit still matches the `repository/commit` embedded in a published `.nuspec`.

Steps:

1. Present the BAR ID, its commit and the evidence above, and get explicit user approval for this named **BAR released** gate.
2. Hand off this command to the user's terminal (the human runs it):

   ```powershell
   darc update-build --id <bar-id> --released
   ```

   The flag is `--released`. If the wrong build was marked, `darc update-build --id <bar-id> --not-released` reverses it; use it only after explicit user approval.
3. Verify the result with `darc get-build --id <bar-id> --output-format json` and confirm the build shows `"released": true`. Record the BAR ID, the command's owner and the verification output in the approval/evidence ledger.

If verification fails or the output is ambiguous, perform a read-only recheck before asking the user to rerun the command.

## After the stage

This stage produces no repository commit. Next, run the **validate-release** playbook: verify symbols
on msdl the same day (Stage 5a), make the shipped source public if needed (monthly Stage 6a), and hand
off the verified GitHub release draft for the human to publish. Then validate full Source Link (5b),
merge to `main` for monthly releases (Stage 6b), follow the support-page decision gate (Stage 7), and verify exact-version consumer
restore through `dotnet-public` the next day (5c) before closeout.
