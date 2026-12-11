# Release Notes

Draft release notes for a `dotnet/extensions` release. This playbook gathers merged PRs between two tags, maps them to affected packages by examining changed file paths, categorizes entries by area and impact, audits experimental API changes, and produces concise markdown suitable for a GitHub release.

> **User publishes: This playbook NEVER publishes a GitHub release.** The agent creates and verifies a draft release, then gives the user its URL and step-by-step instructions to review and publish it interactively in the browser. The agent verifies the tag and release state afterward.

Load/present [the canonical workflow/checkpoint](../references/workflow.md). Drafting can proceed while independent release checks are pending, but state those checks and any explicit exceptions.

## When to run

Start drafting as soon as the release scope is chosen and the official build from the release branch is in progress (internal `internal/release/<major>.<minor>` for monthly releases, public `release/<major>.<minor>` for servicing releases). The pinned build source SHA is the notes target. Save the draft to the session `files/` folder as `release-notes-v<version>-draft.md` (never in the repository) and iterate with the user while publication proceeds. Before the tag gate, revalidate the draft against the final published manifest; any scope or source change means updating the notes.

After Stage 5a, hand off the verified GitHub release draft for the human to publish once the official build source SHA is publicly reachable (for monthly releases, as soon as the Stage 6a `merge/<major>.<minor>` branch is pushed and its PR into `release/<major>.<minor>` is open; do not wait for that PR to merge). Verify publication **before** the Stage 5b Source Link check and the Stage 6b merge to `main`. Do not wait for the next-day Stage 5c consumer restore.

## Context

The `dotnet/extensions` repository ships NuGet packages across many functional areas (AI, HTTP Resilience, Diagnostics, Compliance, Telemetry, etc.). Releases come in two forms:

- **Monthly full releases** — all packages ship together with a minor version bump (e.g. v10.3.0 → v10.4.0)
- **Intra-month patch releases** — a targeted subset of packages ships with a patch version bump (e.g. v10.3.1), typically addressing specific bug fixes or urgent changes

The repository does not follow Semantic Versioning. Major versions align with annual .NET releases, minor versions increment monthly, and patch versions are for intra-month fixes.

The repository makes heavy use of `[Experimental]` attributes. Experimental diagnostic IDs are documented in [`docs/list-of-diagnostics.md`](../../../../docs/list-of-diagnostics.md). Experimental APIs carry no compatibility guarantee, so they may change or be removed; still assess and report downstream impact, especially for highly adopted or transitive APIs, as described in [`CONTRIBUTING.md`](../../../../CONTRIBUTING.md#using-experimental). Graduation of experimental APIs to stable is a noteworthy positive event.

The release tag targets the **official build source SHA**, equal to every selected nuspec repository commit, made publicly reachable by reconciliation when necessary. The cleaned public reconciliation merge has a different purpose and must not replace that target.

## Execution Guidelines

- **Do not write intermediate files to disk.** Use the **SQL tool** for structured storage and querying (see [references/sql-storage.md](references/sql-storage.md) for schema). The composed draft markdown is the exception: keep it in the session `files/` folder so it survives across the multi-day release.
- **Do not run linters, formatters, or validators** on the output.
- **Maximize parallel tool calls.** Fetch multiple PR and issue details in a single response.
- **Package assignment is file-path-driven.** Determine which packages a PR affects by examining which `src/Libraries/{PackageName}/` paths it touches. See [references/package-areas.md](references/package-areas.md) for the mapping. Use `area-*` labels only as a fallback.
- **Scope authority.** The approved final artifact/published manifest supersedes the servicing-prep PR's provisional list. Preserve selected vs closure roles and exact versions.
- **For servicing backports, prefer source PR entries.** When a servicing `release/*` PR backports a `main` PR, use the source `main` PR as the release-notes entry and attribution source unless the backport PR adds distinct release-only user-facing changes.

## Process

Work through evidence gathering proactively within approved scope. Present meaningful checkpoints, not repeated generic "proceed" prompts; gate scope changes, draft creation and publication explicitly.

### Step 1: Determine Release Scope

The user may provide:
- **Two tags** (previous and target) — use these directly
- **A target tag only** — determine the previous release from `gh release list --repo dotnet/extensions --exclude-drafts`
- **No context** — show the last 5 published releases and ask the user to select

Once the range is established:

1. Determine if this is a **full release** (minor version bump) or **patch release** (patch version bump) based on the version numbers.
2. Use the final artifact/published manifest for exact scope. If only a servicing-prep PR exists, mark its scope provisional; do not reask unchanged approvals or infer final scope from PR titles.
3. Get the merge date range for PR collection.

### Step 2: Collect and Enrich PRs

Follow [references/collect-prs.md](references/collect-prs.md):

1. Search for merged PRs in the date range between the two tags.
2. For each PR, fetch the file list and assign packages based on `src/Libraries/{PackageName}/` paths.
3. Enrich with full PR body, reactions, linked issues, and co-author data.
4. Apply exclusion filters (backports, automated version bumps, etc.).
5. Mark remaining PRs as candidates.

Store all data using the SQL tool.

### Step 3: Categorize and Group

Follow [references/categorize-entries.md](references/categorize-entries.md):

1. **Assign categories**: What's Changed, Documentation Updates, Test Improvements, or Repository Infrastructure Updates.
2. **Group by package area**: For "What's Changed" entries, group under descriptive area headings from [references/package-areas.md](references/package-areas.md). Each area heading must clearly identify the packages it covers.
3. **Order by impact**: Within each area, order entries by impact — breaking changes first, then new features, then bug fixes.
4. **Order areas by activity**: Place the area with the most entries first.

### Step 4: Audit Experimental API Changes

Follow [references/experimental-features.md](references/experimental-features.md):

1. For each candidate PR, **fetch the file list and diff** to identify changes to `[Experimental]` APIs. Do not infer experimental changes from PR titles — always verify against the actual files changed.
2. Classify each change: now stable, new experimental, breaking change to experimental, or removed.
3. Derive the conceptual feature name from the actual types/members affected in the diff.
4. Record in the `experimental_changes` SQL table.
5. Present findings to the user for confirmation.

### Step 5: Determine Package Versions

Build the package version information:

1. For **full releases**: use exact final manifest versions; stable, preview and templates may differ. Omit a repetitive uniform table only when it really is uniform; otherwise agree a concise exceptions/table presentation with the user.
2. For **patch releases**: use all selected and closure packages from the final published manifest.
3. Present the version information to the user for confirmation. The user may adjust which packages are included in a patch release.

### Step 6: Draft Release Notes

Compose the release notes following [references/format-template.md](references/format-template.md) and [references/editorial-rules.md](references/editorial-rules.md):

1. **Preamble** — Optionally draft 2–3 sentences summarizing the release theme. Present the preamble options to the user using the `ask_user` tool, offering them the choice of: (a) one of the suggested preambles, (b) writing their own, or (c) skipping the preamble entirely.
2. **Breaking Changes** — stable API breaks only (should be very rare). Include migration guidance.
3. **Experimental API Changes** — from Step 4 results. Group by change type. Omit empty subsections.
4. **What's Changed** — area-grouped entries from Step 3. Omit empty areas.
5. **Documentation Updates** — chronological flat list.
6. **Test Improvements** — chronological flat list.
7. **Repository Infrastructure Updates** — chronological flat list.
8. **Acknowledgements** — new contributors, issue reporters, PR reviewers.
9. **Packages in this release** — use Step 5's verified version presentation, and place this section at the bottom, immediately before Full Changelog. Never assert uniform monthly versions when preview/template exceptions exist.
10. **Full Changelog** — link to the GitHub compare view.

Omit empty sections entirely.

### Step 7: Review and Finalize

Present the complete draft to the user:

1. The full release notes markdown
2. Summary statistics (number of PRs, packages affected, areas covered)
3. Any unresolved items (ambiguous PRs, missing package assignments)

After the user has reviewed and approved the draft, keep it saved locally until the tag gate. At the tag gate, present the finalization options using the `ask_user` tool:
- **Create draft release** — create a GitHub release in draft state with the notes as the body (strip internal `<!-- -->` drafting comments), then hand it to the user to publish in the browser (step 5 below)
- **Save to private gist** — save the draft notes to a private GitHub gist for later use
- **Cancel** — discard the draft without creating anything

Before draft creation/update or publication, perform the provenance/tag preflight:

1. Require **TAG TARGET = official BUILD SOURCE SHA = ALL selected NUSPEC repository COMMITS**. Verify exact source/build/BAR/manifest identities and public commit reachability. Never default to `main`, HEAD or the cleaned reconciliation merge.
2. Inspect the expected `v<version>` tag and draft state. An existing tag must resolve to the approved SHA. Never move/delete a published tag without explicit user direction.
3. If absent, offer **draft without precreating tag** (create the tag on later approved publication) or separately approved tag creation now. Draft approval does not authorize tag publication.
4. For a draft create/update, explicitly send **both** `tag_name: "v<version>"` and `target_commitish: "<official-build-source-sha>"`, plus the intended draft/body state. A target-only PATCH can change `tag_name` to `untagged-*`. Read back tag_name, target, draft, full body and remote tag existence/absence after every update. Retarget an incorrect **draft** safely before publication and reverify; preserve user edits to its body/preamble.
5. **The user publishes interactively in the browser; the agent never publishes.** After the draft read-back passes, give the user its `html_url` and these instructions: open it and choose **Edit**; confirm `v<version>` is the verified existing tag or, if absent, is shown as a new tag created on publish; confirm the target is the official build source SHA (not a branch); confirm the title and rendered body; leave **Set as a pre-release** unchecked; set **Set as the latest release** as appropriate (checked for the newest release line, unchecked for an older-line servicing release); do not click **Generate release notes** or edit the body unless intentionally revising it; then click **Publish release**. After the user reports publication, verify the remote tag resolves to the official build source SHA (peel an annotated tag), and that the release has `draft=false`, the expected latest/prerelease state and the approved body. Deferred/waived validation remains visible; do not claim full release validation.

## Edge Cases

- **PR spans categories**: Categorize by primary intent; read the title and description.
- **PR spans multiple areas**: Place under the most central area; mention cross-cutting nature in the description.
- **Servicing backport pair appears in range**: keep the source `main` PR and exclude the `release/*` wrapper PR unless the wrapper carries distinct release-only user-facing changes.
- **Copilot-authored PRs**: Verify the delegator from `copilot_work_started` or explicit delegation evidence. Assignee/merger status alone is insufficient. Follow [references/editorial-rules.md](references/editorial-rules.md); retain uncertainty instead of inventing attribution.
- **No breaking changes**: Omit the Breaking Changes section entirely.
- **No experimental changes**: Omit the Experimental API Changes section entirely.
- **No user-facing changes**: If all PRs are documentation, tests, or infrastructure, note this in the release notes. The release still proceeds — this repository ships monthly regardless.
- **Patch release with unclear scope**: Ask the user to confirm which packages are included.
- **No previous release**: If this is the first release under the current versioning scheme, gather all PRs from the beginning of the tag history.
- **Version mismatch**: If the tag version doesn't match the version in source files, flag the discrepancy.
- **Large release (100+ PRs)**: Break the enrichment step into parallel batches. Consider summarizing lower-impact areas more aggressively.
- **Cross-repo changes**: Some PRs may reference issues or changes in other repos (e.g. `dotnet/runtime`). Use full markdown links for cross-repo references.
