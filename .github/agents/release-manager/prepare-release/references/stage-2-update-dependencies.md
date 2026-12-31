# Stage 2 - Update Dependencies

This stage is for the **monthly release**. Servicing releases should follow [stages-1-2-servicing-branch.md](stages-1-2-servicing-branch.md) instead.

Update the internal release branch's product dependencies to the pending servicing releases of the **supported** .NET versions using `darc update-dependencies` against Build Asset Registry (BAR) build IDs.

## Supported vs out-of-support .NET versions

The repo keeps building TFMs for .NET versions after they leave public support, but **dependencies for an out-of-support .NET version are frozen**: once a version stops receiving servicing releases, never update its properties again, do not ask the user for its `ReleaseManifest.json`, and do not apply BAR builds for it. Re-check the support status of every targeted .NET version at each monthly release against the [.NET support policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core) and raise any change with the user before Stage 2.

As of December 2026:

| .NET | TFM still built | Dependency role | Properties |
|---|---|---|---|
| 8 | yes (`net8.0`, and the `General-LTS.props` fallback for netstandard/.NET Framework TFMs) | **frozen** (out of support) | `...LTSVersion` |
| 9 | yes (`net9.0`) | **frozen** (out of support) | `...Net9Version` after re-homing (see Sub-stage 0); before that, the unsuffixed `...Version` |
| 10 | yes | **canonical** (updated) | `eng/Version.Details.xml` and the unsuffixed `...Version` after re-homing; before that, `...Net10Version` |
| 11 | yes | **overlay** (updated) | `...Net11Version` |

The canonical line is the newest **supported, stable** .NET release that Maestro tracks; it owns `eng/Version.Details.xml` and the unsuffixed `...Version` properties. Overlays (newer previews/releases) use suffixed properties. When the canonical version leaves support, the next monthly release re-homes canonical ownership (Sub-stage 0) before any updates.

This stage normally has one sub-stage per supported line, run in order and each its own commit:

0. *(One-time, only when canonical ownership moves)* Re-home canonical ownership.
1. Update Dependencies: canonical line (currently .NET 10).
2. Update Dependencies: each overlay line (currently .NET 11).

> **Why the canonical line goes first.** It owns `Version.Details.xml` and the unsuffixed properties. Apply it on a clean tree, keeping intended dependency edits and actual darc feed sources. Layer overlays on top, restoring canonical locations to the canonical values. Frozen properties never move. Discard incidental tooling changes; templating ownership is explicit below.

Review each sub-stage and obtain explicit approval before its commit, following the [stage workflow](../README.md#stage-workflow-monthly-release). There are no automatic commits. Report the commit SHA, then wait for a separate explicit push instruction.

Before committing each sub-stage, review the diff yourself and revert any incidental, non-dependency changes darc introduces (for example, darc sometimes adds a trailing newline to `.config/dotnet-tools.json`). Keep only the intended dependency edits for that sub-stage.

## Prerequisites

- Confirm the working tree is clean and you are on the `stage-release-<major>.<minor>` branch.
- `darc` must be installed and authenticated against BAR:
  - If `darc` is not on the PATH, run `eng/common/darc-init.ps1` (Windows) or `eng/common/darc-init.sh`.
  - On authentication failure, ask the user to run `darc authenticate` in their own terminal. Never ask them to supply tokens in chat or store, echo, or commit tokens.

## Gathering the BAR build IDs (release.dot.net)

The Release Tracker at <https://release.dot.net/releases> is a Blazor WebAssembly app behind Microsoft (MSAL) authentication. The agent cannot reach or render it, so the **user** provides the inputs.

**Collect the BAR build IDs for all supported lines up front, in a single prompt, before running any `darc` commands.** The user can paste the IDs directly from the release page for each pending release (.NET 10 canonical and .NET 11 overlay). Do not require a manifest. If the user supplies one instead, accept pasted `manifests/ReleaseManifest.json` content or a local path and read the `repo` and `barBuildId` from each relevant build entry. Do not request inputs for frozen lines such as .NET 8 and .NET 9.

Warn explicitly that the tracker may stage **multiple releases for the same version line at once**. Confirm the intended month/release date and target versions for every line, not just "latest".

Validate every ID with `darc get-build --id <barId>` before applying it. Verify the repository, commit and actual build assets, and classify the IDs by product/runtime vs SDK/tooling ownership as described below. A valid repo/SHA or latest build alone does not prove that the assets belong to the intended release. If an ID does not resolve or the assets do not establish the intended versions, stop and ask for the missing evidence.

## Validate the release premise before mutation

Present one row per supported target version line (and list frozen lines as "frozen, unchanged"): role/band, old version, intended new version, expected release date/month, BAR IDs and root/repo/SHA, SDK/runtime/package asset versions, and evidence that they belong to that release. Record manifest identity/hash only if a manifest was supplied. Crosscheck VMR root and SDK feature band against runtime and actual package versions; SDK `10.0.402` is not a package patch `402`.

For **each version bump on each target line**, raise a concern and seek explicit user confirmation when advancement of the compared component is greater than one (`new - old > 1`), not when the count of skipped intermediate versions is greater than one:

| Version line | Compare | Normal | Requires explicit concern/confirmation |
|---|---|---|---|
| Extensions monthly product | Minor component within major | `10.10.0 -> 10.11.0` | `10.10.0 -> 10.12.0` |
| Extensions servicing product | Patch component within major.minor | `10.11.0 -> 10.11.1` | `10.11.0 -> 10.11.2` |
| Runtime/ASP.NET/package servicing band | Patch within fixed band | `10.0.12 -> 10.0.13` | `10.0.12 -> 10.0.14` |

The guard applies to both monthly minor bumps and servicing patch bumps. A major/band transition, downgrade or unexplained package-version mismatch also needs explicit confirmation with evidence. Do not apply arithmetic +1 checks to BAR IDs, SDK feature bands, preview counters or build stamps; validate those against the selected release evidence and their own version policy. Record intentional exceptions per row, not as blanket approval for all lines. Recheck this table when scope or inputs change and before availability polls.

## Sub-stage 0 - Re-home canonical ownership (one-time)

Run this only when the canonical line has left support (for 11.1.0: .NET 9 -> .NET 10). It is an engineering change, not a dependency update: no version **values** change, only which properties hold them. Present the plan, then obtain explicit approval before editing and again before committing.

1. Inventory every consumer of the unsuffixed canonical properties and of the outgoing overlay properties (`grep` `eng/`, `Directory.*.props/targets`, `src/`, `test/` for `$(<Name>Version)` and `$(<Name>Net10Version)`), including non-TFM-conditioned uses in `eng/packages/General.props`, `Tests.props`, `ProjectTemplates.props`, and tools.
2. Freeze the outgoing canonical line: add suffixed properties holding its **current** values (for .NET 9: `<Name>Net9Version`, in a `PropertyGroup Label="net9 (frozen; out of support)"` outside the Maestro-automated group), and point its TFM-specific props (`eng/packages/General-net9.props`) at them.
3. Promote the incoming line: set the unsuffixed product properties and their `eng/Version.Details.xml` entries (versions **and** the source `Uri`/`Sha` for each dependency) to the current incoming-line values (for .NET 10: the existing `...Net10Version` values and their BAR provenance), and point its TFM props (`General-net10.props`, including the `ForceLatestDotnetVersions` branch) at the unsuffixed properties. Leave the base SDK-owned `MicrosoftDotNetBuildTasksTemplatingVersion` unchanged during this value-neutral move; project template builds consume it independently of the canonical product line. Retire redundant `...Net10Version` properties only after confirming no remaining consumers.
4. Move properties that only exist for the outgoing line (for example ones with no .NET 10 equivalent) into the frozen group unchanged.
5. Prove the change is value-neutral: for representative projects, evaluate `PackageVersion`/`PackageReference` items for every TFM (`net8.0`, `net9.0`, `net10.0`, `net11.0`, netstandard/.NET Framework where applicable) before and after (for example `dotnet msbuild <proj> -getItem:PackageVersion -p:TargetFramework=<tfm>`), with and without `ForceLatestDotnetVersions=true`. Any difference is a bug unless explicitly approved. Record restore/tooling blockers honestly.
6. Verify `darc get-dependencies` / Maestro will now track the incoming line (subscriptions for the old line should be retired by the user; note this as a follow-up, do not change subscriptions yourself).
7. Commit separately: `Make .NET <new> the canonical dependency line; freeze .NET <old>`.

## Sub-stage 1 - Update Dependencies: canonical line (currently .NET 10)

Before applying the canonical IDs, create a property ownership table from their actual asset lists. Multiple VMR builds can overwrite Arcade and templating values:

1. Apply the selected **product/runtime VMR** build first to obtain the canonical package dependencies.
2. Apply the selected **SDK/tooling VMR** build last for the intended `MicrosoftDotNetBuildTasksTemplating*Version` values.
3. Capture each build's emitted values/feed provenance before the next update. Product packages retain the product owner's versions even if the SDK update overwrites them; templating retains the SDK owner's approved values. If ownership is ambiguous or manifests disagree, stop for evidence/confirmation rather than choosing numeric latest or iteration order.

Apply each classified ID in that deterministic order:

```
darc update-dependencies --id <barId> --no-coherency-updates
```

Then fix up the changes:

1. Set the canonical `eng/Version.Details.xml` entries (version and matching `Uri`/`Sha`) and unsuffixed `...Version` properties to the versions and provenance captured from each approved owner. Restore any canonical product values the SDK/tooling build overwrote. Keep both the pre-existing internal feed sources and the actual darc-added sources used by approved assets in `NuGet.config`.
2. Revert incidental Arcade / Helix tooling file changes under `eng/common/` to the clean sub-stage starting point (darc rewrites these because Arcade ships in the VMR). Keep approved `MicrosoftDotNetBuildTasksTemplating*Version` property updates from the SDK owner; restoring the tooling files does not roll back those dependency versions.
3. Verify frozen properties (`...LTSVersion`, `...Net9Version`) and overlay properties (`...Net11Version`) are unchanged; revert any darc touched.
4. Discard incidental SDK/toolset changes (including `global.json` and the tool manifest) and unrelated edits; "canonical" does not authorize unrelated updates.

Review, obtain approval, then commit only `eng/Version.Details.xml`, `eng/Versions.props` and `NuGet.config`:

```
git commit -m "Update 10.0 dependencies"
```

## Sub-stage 2 - Update Dependencies: overlay lines (currently .NET 11)

Classify each overlay's BAR IDs and record their asset/property ownership as in Sub-stage 1. Apply the product/runtime VMR build first, then the SDK/tooling VMR build for the intended templating version. Capture emitted versions and feed provenance before the next update; if ownership is unclear, stop for evidence and confirmation rather than choosing the numerically latest value.

```
darc update-dependencies --id <barId> --no-coherency-updates
```

Overlay procedure:

1. Restore `eng/Version.Details.xml` to the canonical sub-stage state (or the clean starting point for later overlays).
2. Revert incidental Arcade / Helix and SDK/toolset file changes as in Sub-stage 1.
3. `NuGet.config` -- keep both the pre-existing and actual darc-added internal feed sources; do not synthesize URLs or assume a fixed count.
4. In `eng/Versions.props`, set the matching suffixed product properties (for .NET 11, `...Net11Version`) to the versions captured from the overlay's product/runtime build, not the SDK build's subsequent output. Restore unsuffixed canonical product properties and leave frozen properties and other overlays unchanged. Keep the SDK-owned base `MicrosoftDotNetBuildTasksTemplatingVersion` needed by project template builds only when the overlay's SDK is its approved owner; do not invent a suffixed templating property without a consumer.
5. Verify that every overlay dependency (including `System.Numerics.Tensors` and test-only packages) resolves from the staged trusted feeds. Do not silently replace missing versions with earlier bands.

Review, obtain approval, and commit only `NuGet.config` and `eng/Versions.props`:

```
git commit -m "Update 11.0 dependencies"
```

## Final checks for every sub-stage

Before each commit, compare final properties to the ownership table: canonical details/unsuffixed properties, overlay suffixed properties, **unchanged frozen properties**, the intended templating properties, and the actual darc-produced feeds needed for those exact assets. Revert incidental `global.json`, tool manifest, common/Arcade/Helix files and unrelated properties, preserving any pre-existing user work. Recheck both Stage 1 [private-feed setup scripts](stage-1-prepare-internal-branch.md#2-nugetconfig) after the cleanup. Retain no guessed feed URLs. Validate evaluated dependency/package versions and restore provenance; record an inaccessible feed as a blocker, not a passed restore. Never run a whole-file restore on a file that also contains unrelated user changes.

## After the stage

Do not push from within this stage. Pushing the `stage-release-<major>.<minor>` branch is a separate, user-directed step. When it happens, resolve the internal remote by its URL rather than assuming a remote name, which varies between clones.
