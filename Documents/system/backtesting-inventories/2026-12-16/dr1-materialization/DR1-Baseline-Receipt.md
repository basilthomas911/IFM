# DR1 isolated development baseline — built, not started

Source: **`9d002d5b56ec58fd5af4730391cb492cd82e1107`**, branch `codex/dr1-baseline`, at `C:\Users\basil\.codex\worktrees\ifm-dr1\ifm`. The original main checkout remains at `5f41cce587fab9de6b7c5f20750502bebcf20ccf`, with all 43 existing non-documentation changes preserved byte-for-byte. W02 remains NotStarted and testing remains stopped.

## Source completeness supplement

The approved 18-file recipe was materialized and committed as `4e21ea662427327cdbaeb953e363657e8249db69`. A clean API build exposed two required pre-existing SystemAdmin output-reader source files omitted by the broad `artifacts/` ignore rule. Both files match the original development DLL/PDB source checksums. They were copied unchanged and explicitly tracked in the final commit above. No strategy behavior or reader implementation was edited. This is recorded as **DR1.1 — source completeness supplement**, rather than silently claiming the original recipe was complete. The ignore rule itself is unchanged; tracked files survive future checkouts.

[Original source receipt](source-receipt.json), [two-file supplement and hashes](source-completeness-supplement.json), [all materialized source hashes](materialized-source-files.json).

## Complete package set

All eleven roles were built from the isolated source. Scheduler administration/tasks and the market-data recovery worker are included as actual development dependencies. Managed outputs use .NET SDK 11.0.101 / Debug; native market data uses Rust 1.100.1 / development; eGui uses pinned Rust 1.97.1 / development / static CRT.

| Role | Directory within isolated checkout | Files |
| --- | --- | ---: |
| Api | `TomasAI.IFM.Application.Api.Server/bin/Debug/net11.0` | 261 |
| NativeMarketData | `.artifacts/rust-marketdata-package/Debug` | 163 |
| Manager | `.artifacts/rust-marketdata-development/Manager` | 67 |
| Scheduler | `.artifacts/scheduled-tasks/development/Host` | 140 |
| Egui | `.artifacts/standalone-rust-ui/app` | 3 |
| PreparationLauncher | `Preparation/Launcher` | 7 |
| RecoveryWorker | `.artifacts/dr1-recovery-worker` | 84 |
| SchedulerAdministration | `.artifacts/scheduled-tasks/development/Administration` | 145 |
| FuturesMarketClose | `.artifacts/scheduled-tasks/development/Tasks/FuturesMarketClose` | 97 |
| FuturesMarketOpen | `.artifacts/scheduled-tasks/development/Tasks/FuturesMarketOpen` | 97 |
| SetClosingPrice | `.artifacts/scheduled-tasks/development/Tasks/SetClosingPrice` | 97 |

Package manifest SHA-256: `bcfee99230fbde89feaf52d59e4dcf6a6b239b766c04195e56044ace39943741`. All 158 inspected IFM DLL copies report the final source commit. All 16 selected managed assembly/PDB pairs match their identities and represented physical source documents. The 934 unique missing PDB document paths are generated virtual sources under obj; none is an omitted physical application source path. Native DLL/symbol copies match their build output; eGui passed its static package dependency audit. These checks are not runtime ABI, startup, UI or trading acceptance.

[Full recursive package hashes](development-package-manifest.json), [coherence checks](package-coherence.json), [source/PDB checks](package-source-correspondence.json), [restore-input receipts](managed-restore-inputs.json).

## Effective configuration capture

A separate configuration-only probe resolved real .NET provider precedence for Manager, API, native host, Scheduler, Scheduler administration, three scheduled tasks and recovery-worker logging. It loaded no IFM host or application services. Manager options used the actual binder, UI-selection method and validation method. A separate inspector linked the actual DR1 eGui FileSettings library to resolve its known setting names from the explicit Development profile and captured environment; it opened no UI or network connections.

The configuration catalog was exported from `ifm_application_development` in one repeatable-read, read-only transaction: **128 tables / 20,768 rows**. Published version/reference identities, payload hashes and assignment scopes are recorded, including 18 Published and four Draft catalog versions and five enabled catalog assignments. Administrative read access was used; this does not test application credentials or certify which session-specific policy the running application will select.

Raw configuration/environment/catalog snapshots are ACL-restricted to the current Windows identity and SYSTEM under `C:\Users\basil\AppData\Local\TomasAI\IFM\Baselines\DR1-faa42a0360e0`. Public evidence contains selected non-secret values, provider origins, identifiers and hashes. Resolved credential-bearing connection strings were not constructed or persisted.

The API retains the existing net10-named content-root directory as a data/configuration owner, not as a binary source. All **21 persistent owner paths remain unchanged**. Its old relative recovery-worker binding was overridden in the staged package environment to the new DR1 worker. Source and preserved API Development profiles differ only at that worker-path key. The Scheduler uses isolated task binaries while retaining the existing TaskRunRoot and persisted schedule state. No schedule was seeded, enabled, disabled or executed.

[Configuration origins and selected effective values](effective-configuration-summary.json), [input file identities](configuration-inputs.json), [catalog snapshot receipt](published-configuration-snapshot.json), [published identities and scopes](catalog-identities.json).

## Preserved environment and remaining limits

All 974 recorded installed artifact files are unchanged, as are the original pending source files and original ignored readers. User and machine environment variables are unchanged. Existing process/container observations are retained; no IFM service, UI, task, test, database migration, recovery operation or development ownership/handoff was started. The baseline is staged separately and is not deployed into the existing VS Code launch paths. The preparation launcher was built into this checkout, without publishing to shared StackOwnership/Launcher or acquiring any lease.

Runtime-only session IDs, handoff tokens, recovery directories and per-invocation worker/task parameters were deliberately not allocated. No live startup health, financial lifecycle, runtime generation initialization, effective session policy selection or full conditional service graph was exercised. W01's harness compatibility blockers remain visible. This completes source materialization, development packaging and configuration capture; it does not claim runtime qualification or start W02.

[Preservation proof](preservation-proof.json), [current baseline status](baseline-status.json).
