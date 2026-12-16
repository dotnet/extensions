# Stage 5 - Verify Package Dependencies, Source Link, and Symbols

The publish-release playbook published the packages to nuget.org (through the `extensions-nuget-release` pipeline), confirmed all exact-version website listings, and promoted/assigned the official release build to the public `.NET <major>` channel. The nuget.org API is not reachable from this environment: use nuget.org web pages for listings and run consumer restore through the `dotnet-public` Azure Artifacts mirror. Stage 5 runs in three parts on different clocks (see the [canonical workflow](../../references/workflow.md)):

- **5a, same day:** after verified channel assignment, check matching msdl symbols (Sub-stage 2, `-MetadataOnly`).
- **5b, after source and release are public:** full Source Link URL/checksum validation after the human publishes the GitHub draft in the browser. The official source commit must already be public (Stage 6a for monthly releases), avoiding a circular Stage 5 -> Stage 6 -> Stage 5 gate.
- **5c, next day:** consumer restore through `dotnet-public` (Sub-stage 1). The mirror does not serve new versions until roughly a day after publication, so finish same-day work first and make 5c the last gate before closeout. Same-day NU1102 for the exact candidate version is `waiting`, not a failure.

## Prerequisites

- publish-release is complete: packages published to nuget.org and the official release build assigned/promoted to the public `.NET <major>` channel.
- The `sourcelink` and `dotnet-symbol` global tools (`dotnet tool install -g sourcelink`; `dotnet tool install -g dotnet-symbol`).
- The final published manifest from publish-release is known. It is authoritative for both tracks and
  identifies selected packages separately from dependency-closure packages. For servicing releases,
  do not fall back to the provisional package list in the servicing-prep PR.

## Sub-stage 1 - Verify exact-version dependency resolution (5c, next day)

Follow [package scope and dependency validation](../../references/package-scope-and-dependency-validation.md).

Apply the shared invariant to every package in the final published manifest by running `Test-DependencyResolution.ps1 -Mode Published` (feeds only) and record its JSON report. Run it about a day after publication; if it still reports exact-candidate NU1102, agree another bounded window. Any other failure code is a real finding; classify it under [post-publication findings](../../references/workflow.md#post-publication-findings) (an unresolvable published package is blocking). A user-approved restore defer/waiver must remain an exception, not a pass.

## Sub-stage 2 - Verify Source Link and symbols (5a same day, 5b after source is public)

Check the [candidate validation guidance](../../references/candidate-validation.md) before running these checks.

Run the Source Link sweep against the folder containing the published packages for this release scope:

```
& .\.github\agents\release-manager\validate-release\scripts\Test-SourceLink.ps1 `
    -PackageDir "<selected-package-folder>" -Mode Published -MetadataOnly `
    -ReportPath "<retained-msdl-metadata-report.json>"
```

The helper examines **every lib DLL/TFM**, checks DLL/PDB identity/checksum and usable mapping, and retains structured per-asset results/logs. `-MetadataOnly` records `metadata-valid`, not full `valid`. After verifying the GitHub release and its tag, rerun without `-MetadataOnly` for full URL/checksum validation. Expected no-lib template/tool/analyzer packages must be reviewed against the manifest.

Use the report's explicit results: valid/metadata-valid, no-lib-dll, symbols-not-found, symbol-download-failed (transport/tool error), unsupported-pdb, artifact-mismatch, identity-mismatch, metadata-empty/metadata-invalid, source-url-unreachable, checksum-mismatch, or sourcelink-failed when the tool cannot establish a narrower cause. A failed tool invocation is never "not indexed". The helper requires PowerShell 7.4+; exit 1 indicates failed/partial verification, exit 2 an incomplete run/tooling/input error. Keep the JSON report even when the process fails. Without `-ReportPath`, stdout contains only JSON; failure/partial-sweep diagnostics go to stderr. Use `-Max` only for diagnosis: a partial sweep cannot pass release sign-off. Offline regression coverage is in `scripts/Test-SourceLink.Tests.ps1` (Pester 5+ and a local SDK compiler; no external operations).

msdl can lag for individual PDBs after channel assignment (11.1.0: 2 of 275 assets returned 404 in the first same-day sweep while their Stage 4a original PDBs were valid). Rerun only those assets within a bounded window before diagnosing; assets still failing after the window are [post-publication findings](../../references/workflow.md#post-publication-findings) (normally non-blocking, so file an issue). Use bounded waits from the canonical workflow. On expiry recheck intended versions, channel assignment, DLL/PDB identities and transport before retrying. Compare original `.symbols.nupkg` Portable PDBs with msdl by GUID/stamp/checksum, length and SHA256; native `PdbArtifacts` are not a like-for-like comparison. A Source Link record with zero payload is broken metadata, not propagation. A website "MissingSymbols" label is a hint, not a diagnosis; a prior successful full sweep is stronger evidence. Do not assert an unverified build/sign/pack cause or claim this helper repairs shipped PDBs.

**Full sign-off requires resolved dependencies and `valid` for every selected library DLL/TFM.** If the human directs other public actions despite failed/unrun checks, record the precise exception and approval, keep the checks failed/unrun, and distinguish that decision from full validation.

## After the stage

After recording the same-day symbol/metadata results:

- **Monthly release:** perform Stage 6a to publish cleaned source history. Once its `merge/*` branch is pushed and the PR is open (without waiting for the merge), hand off the verified GitHub draft for human publication (write-release-notes), then finish Stage 5b's full URL/checksum checks before Stage 6b. Stage 6b requires the actual release PR merge, not speculative history.
- **Servicing release:** hand off the verified draft for human publication, run 5b afterward, then continue with **Stage 7 - Support-Page Follow-up** unless the user explicitly
  requested Stage 6 reconciliation.
- **Both:** tag and GitHub release do not wait for 5b or 5c. Return for 5c the next day before closeout.
