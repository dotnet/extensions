# Publish Release

Publishes a prepared `dotnet/extensions` release. This playbook supports both tracks:

- **Monthly release**: land the prepared branch on `internal/release/<major>.<minor>`, then publish and promote.
- **Servicing release**: after servicing-prep PR merge, wait for mirror, run official build from `release/<major>.<minor>`, then publish selected packages.

Run this playbook after **prepare-release** is complete. Both stages are **operational** -- they push, queue pipelines, publish, and promote rather than producing ordinary commits -- and every push, publish, and promotion is **irreversible**. Run each stage only on explicit user instruction, and pause for confirmation before every irreversible action.

Load/present [the canonical workflow](../references/workflow.md) and the current checkpoint. Load [candidate/build/artifact gates](../references/candidate-validation.md) before Stage 3.

## Stage 3 - Build

Stage 3 has two variants:

- **Monthly release**: land the prepared `stage-release-<major>.<minor>` branch on `internal/release/<major>.<minor>`, then run the official build that produces `PackageArtifacts`.
  Follow [references/stage-3-build-monthly.md](references/stage-3-build-monthly.md).
- **Servicing release**: after the servicing-prep PR merges into `release/<major>.<minor>`, wait for mirror and run `extensions-ci-official` from that public release branch.
  Follow [references/stage-3-build-servicing.md](references/stage-3-build-servicing.md).

Once the matching official build is in progress, start the **write-release-notes** draft in parallel (saved to the session `files/` folder) so the notes are reviewed and approved well before tagging.

## Stage 4 - Publish and Promote

First freeze the artifact manifest and dependency closure and check **original Portable PDB identity and usable Source Link metadata** (Stage 4a). Use the verified **`extensions-nuget-release`** pipeline with the official build ID and an explicit package list (Stage 4b): a `validateOnly` dry run first, then the real run, which requires the publishing service's release approval from the Engineering Security and Release Platform (ESRP). The agent never runs `dotnet nuget push` or handles API keys. Use nuget.org web pages only for exact-version listings. Verify/promote the official build's public channel assignment so symbols reach msdl. After publication and channel assignment are confirmed, the human marks the BAR build released (`darc update-build --id <bar-id> --released`); this step is required, and the agent verifies `"released": true`.

For servicing releases, use the merged servicing-prep PR description for the selected roots and provisional exclusions. The approved artifact-derived manifest governs the final package list and dependency closure.

Read and follow [references/stage-4-publish-and-promote.md](references/stage-4-publish-and-promote.md).

Before requesting approval for the real run, complete the mandatory
[upstream publication gate](../references/package-scope-and-dependency-validation.md#upstream-publication-gate):
required upstream .NET SDK package versions must be listed on the nuget.org website. A successful
dry run or internal-feed restore does not satisfy this prerequisite. Then require a passing
prepublication dependency restore for the same manifest; recheck both gates before queueing the real run.

## Next

Once the packages are published, channel assignment is confirmed and the BAR build is verified as released, run **validate-release** to verify symbols on msdl and complete post-release checks.
