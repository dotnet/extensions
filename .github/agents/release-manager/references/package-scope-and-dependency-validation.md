# Package Scope and Dependency Validation

Whenever package scope is determined:

1. Separate independently changed or human-selected packages (**Selected**) from packages included
   only because an in-scope package depends on them (**Dependency closure**).
2. Recursively include every direct/transitive dependency produced by `dotnet/extensions` that is
   required at the release version. Record the requiring parent and exact dependency requirement.
3. Present both groups separately and obtain explicit human approval. Recompute after every scope
   adjustment; a dependency-required package cannot be held back.

Monthly releases start with all releasable packages. Servicing releases start with selected roots.
Preparation may use project metadata provisionally, but the official `PackageArtifacts` `.nuspec`
files determine the final closure and published manifest.

Pin each selected artifact's exact ID/version (including preview/template-specific versions), expected NuGet owner, path/hash, source SHA, AzDO/BAR IDs and nuspec repository commit. Monthly does **not** imply a uniform version: stable, preview and independently versioned templates may coexist. Require all selected nuspec repository commits to match the official build source SHA; investigate any mismatch. Exclude internal transport packages; a required internal dependency is a packaging blocker. Publish only individually approved manifest paths, never a wildcard directory.

## Upstream publication gate

**Never publish `dotnet/extensions` packages until the upstream .NET SDK release's required
packages have been published.** This is a hard ordering prerequisite for monthly and servicing
releases, not a validation check that can be waived. Complete it before requesting real-publication
approval and recheck the evidence immediately before queueing `validateOnly=false` (including retries).
Build preparation, artifact inspection, notes and validate-only runs may proceed while waiting.

1. Derive the required upstream package IDs and version requirements from the approved artifact
   nuspecs across every dependency group/TFM, plus their transitive dependency closure from staged
   packages or approved Azure Artifacts feeds. Separate packages produced by this repo from upstream
   framework packages; a `Microsoft.Extensions.*` prefix does not establish repository ownership.
   Record the exact upstream versions chosen to satisfy ranges, and preserve the release's required
   servicing baseline rather than substituting an older or unrelated version. Include retained
   out-of-support TFMs' actual dependencies without updating their frozen versions.
2. For efficient waiting, group newly required upstream packages by independently published cohort
   (producer/release pipeline and version). Choose the smallest representative set covering those
   cohorts, with each representative actually required by this candidate. Record the provenance and
   coverage rationale. Do not assume one package covers every producer or .NET version. If publication
   grouping is unknown, monitor one per observed producer/version provisionally; do not claim proven
   cohort coverage.
3. Check only `https://www.nuget.org/packages/<id>/<version>` using browser or headless web GET.
   A passing observation requires the page's package identity, displayed version and expected owner
   to match, with no "specified version ... was not found", fallback, unlisted or unavailable notice.
   HTTP 200, the requested URL, or a version appearing elsewhere on the page is insufficient.
   Transport/auth/throttling failures mean **unknown**, not missing or passing. Never use NuGet APIs,
   package downloads or nuget.org restores for this gate.
4. Monitor only pending representatives within an agreed bounded window (default: three observations
   over 30 minutes), honoring retry guidance and recording UTC observation time, URL, requested/displayed
   version and result. Stop on expiry and report the remaining blockers; do not start an unowned or
   indefinite watcher. Once representatives pass, check the website listings for **all required
   upstream package/version pairs** before declaring the gate passed. Reuse recorded evidence for
   unchanged, already published dependencies; investigate partial publication rather than inferring
   success from a sentinel. Missing transitive/provenance evidence remains unknown and blocks sign-off.
5. Bind the full listing evidence and representative coverage to the source/build/BAR and manifest
   hash in the approval ledger. An internal feed restore, an upstream announcement, SDK availability,
   BAR promotion or a green validate-only pipeline is not proof of public NuGet publication. Website
   listings establish listing only, not consumer restorability: retain the dependency-resolution gate
   below and Stage 5's clean mirror restore. Source, version, dependency or scope changes invalidate
   affected evidence.

The 11.1.0 release required upstream packages at both `10.0.16` and
`11.0.1`. `System.Text.Json` and `Microsoft.Extensions.ObjectPool` at each version are a small
initial monitoring set for runtime and ASP.NET Core package families; confirm producer/publishing
cohorts from dependency provenance before treating that coverage as established. These four listings
are sentinels only, not a replacement for the complete upstream listing check. Derive future
releases' package/version sets afresh; do not hardcode these versions into a general monitor.

## Dependency resolution

Run `validate-release/scripts/Test-DependencyResolution.ps1` as the gate; do not hand-roll restores. It requires a nonempty approved manifest (tab-separated `id version filename sha256`, `#` comments allowed) and checks each artifact's SHA256 and nuspec identity. For every applicable TFM, it restores a throwaway consumer with a version-pinned `PackageReference`, or for template/tool packages a `PackageDownload` plus explicit references for that nuspec dependency group; this validates their dependencies even though `PackageDownload` does not restore them. It writes a clean `NuGet.config` (`<clear />`), a fresh global packages folder and HTTP cache, and suppresses the repo's `Directory.*` imports, so run it with an installed SDK from any directory.

```powershell
# Prepublication gate (after the upstream listing gate passes, before requesting real-run approval)
& .\.github\agents\release-manager\validate-release\scripts\Test-DependencyResolution.ps1 `
  -ManifestPath <manifest.tsv> -PackageDir <extracted PackageArtifacts> -ReportPath <deps-pre.json>
# Stage 5 consumer check (after propagation): feeds only, no local source
& .\.github\agents\release-manager\validate-release\scripts\Test-DependencyResolution.ps1 `
  -Mode Published -ManifestPath <final-manifest.tsv> -PackageDir <same packages> -ReportPath <deps-published.json>
```

- **Prepublication** adds the package folder as a local source; the exact candidate versions must resolve from it, and every other package (upstream dependencies and older floors of our own IDs) must resolve from `-Feed` (default `dotnet-public`).
- **Published** restores everything from `-Feed` only; the package folder supplies metadata.
- Exit `0` = all resolved; `1` = a check failed (restore error, NU1101/NU1102/NU1603/NU1605/NU1107/NU1608/NU1202, a candidate from the wrong source, hash/identity mismatch); `2` = incomplete or unknown (NU1301-class source failures, `-Max` partial runs, script errors). Exit `2` is never a pass. NU1603 prepublication usually means an upstream version has not reached the mirror yet: confirm with the upstream listing gate and rerun within a bounded window.
- The JSON report records SDK, feeds, manifest hash, per-package TFMs, each direct dependency's range vs. resolved version and source, and every resolved upstream package/source. Attach it to the ledger.
- Pester tests: `Invoke-Pester .\.github\agents\release-manager\validate-release\scripts\Test-DependencyResolution.Tests.ps1` (run from `pwsh -NoProfile` if a profile module shadows Pester commands).

Before publishing, require exit `0` for the approved manifest after the upstream listing gate passes; an exception to another validation check does not satisfy this gate. After propagation, repeat the check for every published package (including no-lib packages) through the `dotnet-public` mirror with no staged source. Mirror lag or a transport failure is not proof that a package is missing, and a website listing is not proof of consumer restore. Record the actual results and any approved postpublication exception under [the workflow contract](workflow.md). Scope/source changes invalidate the manifest and dependent approvals/build evidence.
