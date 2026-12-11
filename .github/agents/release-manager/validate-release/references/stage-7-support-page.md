# Stage 7 - Support-Page Follow-up

The [.NET Platform Extensions support policy page](https://dotnet.microsoft.com/en-us/platform/support/policy/extensions)
lists supported packages and current versions. This stage differs by release type and package novelty.

## Decision gate

Use [the canonical checkpoint](../../references/workflow.md). For this one-file website task, prefer an existing checkout or bounded shallow/partial checkout/worktree; do not pay for a full clone unnecessarily. Do not create a long-lived project in ephemeral session storage without an explicit retention plan.

1. Determine whether the release is **monthly** or **servicing**.
2. Determine whether the shipped scope includes any **newly published packages**.

Then follow one path:

- **Monthly release** -> review partner-team PR (Path A).
- **Servicing release, existing packages only** -> skip Stage 7 (Path B).
- **Servicing release with new package(s)** -> release manager authors `dotnet/website` PR (Path C).

## Completion criteria

For Paths A and C, Stage 7 is complete for release purposes once a `dotnet/website` support-page PR **exists** for this release, whether the partner team or the release manager opened it, and its **diff** matches the release (version, release date and any required package or out-of-support changes). Record the PR URL and the reviewed head SHA in the approval/evidence ledger.

An open PR is an acceptable end state. The `dotnet/website` team owns merging and deploying it. Do not block release wrap-up or closeout on its merge, deployment or the live page, and do not poll for them. Note the PR's state in the closeout report.

## Path A - Monthly release (review partner-team PR)

The support page is maintained by a partner team in the monthly flow; this path is a review.

## Steps

1. **Find the pull request** into [`dotnet/website`](https://github.com/dotnet/website) that updates the extensions support page for this release (it edits `website/src/netlandingpage/Pages/platform/support/policy/extensions.cshtml`). Search open and recently-merged PRs.
2. **Review it** for this release:
   - The supported version and its release date are updated to this release.
   - The previous minor version has moved to the out-of-support table with the correct end-of-support date.
3. **Check the package list** against what shipped. Compare the page's listed packages to the packages published in this release, and flag any that are missing -- in particular:
   - **Newly published** packages (new in this release).
   - **Recently-stabilized** packages (previously preview, now stable as of this release).

   Exclude preview-only packages, which are not listed.
4. If the pull request is missing or incomplete, raise it with the partner team. If the user chooses to author the rollover PR instead, follow the authoring guidance below with the usual commit, push and PR gates; the result satisfies Stage 7 the same way a partner-team PR does.

Treat monthly version/date rollover and missing stable package entries as separate review scopes; confirm whether the user wants a separate entries PR. A missing stable entry may be an older omission, not a newly introduced package. Exclude preview-only entries by page policy. Use prior PR **diffs**, not titles, to distinguish monthly rollover from patch updates.

## Path B - Servicing release with existing packages only

No support-page PR is required. Record that Stage 7 is intentionally skipped because the servicing
release did not introduce new package entries.

## Path C - Servicing release with newly published package(s)

In servicing flow, the release manager owns the website update when a new package is introduced.

1. Create a PR in [`dotnet/website`](https://github.com/dotnet/website) updating
   `website/src/netlandingpage/Pages/platform/support/policy/extensions.cshtml`.
2. Update:
   - supported version and release date for this release,
   - package list entries for newly published packages,
   - any required out-of-support table changes.
3. Ensure preview-only packages are not listed.
4. Submit the PR, verify its diff and record its URL. Merging and deploying it belong to the website team (see [Completion criteria](#completion-criteria)).

For either authoring path, recheck open **and recently merged** partner PRs by changed file/content immediately before push/PR creation; an earlier title-only sweep is insufficient. If the user chooses an overlapping partner PR, abandon the duplicate work without pushing it. Keep package publication date, GitHub release date and page "Last updated" edit date separate; confirm intended date semantics and preserve unrelated page history.

## After the stage

Stage 7 is satisfied once the selected path's [completion criteria](#completion-criteria) are met or the stage is intentionally skipped (Path B). The remaining gate is the next-day 5c consumer restore. The release is complete once symbols are public (Stage 5), branch reconciliation is complete when required (Stage 6), Stage 7 is satisfied and 5c has passed or has a recorded exception.
