# Snapshot workflow source baseline and package recommendation

**Revision:** 1.0. **Recommendation:** `SB1-a91d0deec37c`.  
**Status:** Recommended exact source recipe and package-owner selection; not materialized, built, runtime-qualified or deployed. SP02 remains NotStarted.  
**Basis:** [SP00/SP01 assessment](../snapshot-sp00-sp01/SP00-SP01-Assessment.md), [specification revision 1.1](../../../ES-Daily-Strategy-Data-Snapshot-Specification-v1.md) and [implementation plan revision 1.1](../../../ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md). Three subagents reviewed main deltas, candidate/overlay source and package receipts independently.  
**Boundary:** Documentation and read-only comparisons only. No application code/configuration changes, merge, worktree creation, build, restore, tests, database access, Development start or lifecycle run. DR1, main, candidate and historical evidence remain intact. Development remains stopped.

## 1. Recommended decision

Use **the frozen DR1 source base + the existing candidate harness implementation + nineteen explicit later Development deltas**, selecting the candidate's final supervised-SDK owner graph. Do not adopt either dirty working tree wholesale as an accepted runtime, re-port changes already in DR1, or mix installed DLLs into a supposedly coherent package.

The exact immutable input recipe is [source-baseline-selection.json](source-baseline-selection.json), recipe SHA-256 `a91d0deec37c011d05b0277aa8d045f7c3c12c7b3e31217315620b5cfd8cd608`. It binds the full candidate pending-file inventory, per-file dispositions, nineteen main source hashes, DR1 source manifest, selected project selector and SDK closure. [Main/DR1/candidate comparisons](main-dr1-candidate-comparison.json) distinguish missing paths from matching files.

| Layer | Exact selection |
|---|---|
| Frozen base | DR1 `9d002d5b56ec58fd5af4730391cb492cd82e1107`, plus the DR1.1 materialized-source manifest; never edit the existing `ifm-dr1` checkout |
| Existing harness foundation | Current inventoried bytes in `C:/Users/basil/.codex/worktrees/ifm-dr1-blockers/ifm`, branch `codex/dr1-blocker-resolution`; the 1,168 pending non-documentation files are hash-pinned and individually classified, not represented by HEAD alone |
| Main additions | Nineteen specified Development fixes/tools/tests from `C:/repos/IFM`; four already match candidate bytes, so only fifteen paths differ or are absent in the candidate |
| Conflicting legacy behavior | Prefer candidate's removed-readiness-mask behavior; do not import main's unavailable-to-NoTrade branch, its old assertion or masked-state caption |
| Active infrastructure selection | `TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/SupervisedSdkRuntime.references.props` |
| SDK source | Private NATS 3.0.1 at upstream `8405853a0b30c16d487755d47d12782ea5379dd8`, bound to closure manifest SHA `0fac30e29b87cc9e01dbfd45dfdc52f460bd740a1c4c58ea04093bde131bf7d4` |
| Workload | DailyFutures with explicit options exclusion. Shared options source can remain; its presence is not permission to enable options backtesting |

A future clean materialization may use `C:/Users/basil/.codex/worktrees/ifm-snapshot-sb1/ifm`; this path has not been created. Source-choice recommendation is complete; an accepted binary reference requires the later explicit build/package/qualification gates. These source choices retain current behavior as a foundation, including known eligibility/read dependencies that SP03–SP07 must redesign; they do not claim the snapshot implementation already exists.

## 2. Main changes: keep, reject or retain outside new acceptance

The [62-file disposition manifest](main-file-dispositions.json) is authoritative for source hashes and individual choices. The [1,168-file candidate disposition manifest](candidate-file-dispositions.json) classifies the separate candidate without deleting historical sources. A rejection below rejects adoption into the new active behavior; it does not delete the original file or erase evidence.

| Area | Recommendation |
|---|---|
| Sixteen main files already identical to DR1 | Keep the already-materialized financial recovery, execution-history and original-attempt behavior. Do not reapply those main patches. Retain any newer candidate infrastructure adaptations rather than overwriting them with the old whole file. |
| Nineteen later Development paths | Keep the atomic groups in §3. Preserve rollover/startup/grant-recovery functionality and tests; these are separate from strategy policy changes. |
| `FailRegimeDiscovery.cs` | Select candidate production correction; reject main's parameter-readiness-to-Completed/NoTrade masking hunk. |
| `WorkflowReadinessOutcomeTests.cs` | Reject the main test's masked-NoTrade expectation. That exact test file is absent in candidate; there is no imaginary candidate replacement to select. Add the actual unavailable-state regression in SP05. |
| `StrategyWorkflowStageReasons.cs` | Select candidate source. Do not introduce main's added masked-NoTrade caption as a definition of new strategy outcomes. Legacy display compatibility, if required, is explicitly separate. |
| Main replay/chart/console/Rust UI changes | Prefer newer candidate implementations. Preserve append/caption/chart intent and adapt only demonstrably missing behavior; do not overwrite newer candidate files wholesale. |
| Main-only Outlook/console regression tests | Preserve their behavior expectations as regression inputs, not automatic byte copies into an incompatible candidate test suite. Qualify adapted tests against actual new contracts in SP17. |
| Old happy-row qualification helpers and matrix driver assumptions | Retain as legacy evidence/tools. Old Approved/NoTrade/Continued-only validation cannot certify new Waiting/NotApplicable/Unavailable outcomes or actual financial submission. Adapt independently under SP10/SP13/SP17. |
| Synthetic/date-shifted VX companions | Retain only as declared authored display fixtures. Do not use them as genuine history/feed/Market Outlook analytics parity. They are unnecessary for SnapshotDecision. |
| Original collector/attempt scripts | Preserve original evidence/fresh-state intent; use candidate ownership/worker protocol and new case/effect schemas. Never let old driver output certify a new contract implicitly. |

The sixteen already-DR1 paths cover paper owner/route/subscription files and tests, execution event-store/history tests, financial publication recovery and command contexts, workflow dispatch/recovery, submission route, and new-attempt script/test. The machine manifest lists them exactly. Their persistence semantics remain existing financial recovery, not an executable realtime strategy backlog.

## 3. Nineteen main Development deltas to retain together

Paths below are full relative source paths or clearly scoped directory/filename combinations; every full path/hash is recorded in the source recipe. No file was copied or changed during this recommendation.

| Group | Exact paths | Why / scope |
|---|---|---|
| Financial retirement/grant recovery — 5 | Core `DependencyInjection/Domain/RegisterPortfolioFinancialServices.cs`; Core `Startup/ParameterSets/EsDailyExecutionSession.cs`; Core new `Startup/ParameterSets/EsDailyGrantRecoveryCheckpoint.cs`; Portfolio `Execution/EsDaily/Persistence/EsDailySubmissionRecoveryStore.cs`; `TomasAI.IFM.LivePipeline.IntegrationTests/EsDailyGrantRolloverRecoveryTests.cs` | Keep registration, committed retirement read and restored-owner checkpoint handling together. Preserve existing financial recovery; no new strategy replay or grant permission inferred. |
| EMA/native seed recovery — 5 | Core `HostedServices/EmaRegimeWarmupService.cs`; `TomasAI.IFM.Application.MarketData.Rust/host/Seeding/NativeFuturesSeedReplay.cs`; `TomasAI.IFM.Application.MarketData.Rust.Host.Tests/NativeSparseFiveMinuteSeedTests.cs`; same test project `NativeSparseIntradaySeedTests.cs`; `TomasAI.IFM.LivePipeline.IntegrationTests/EmaRegimeWarmupRecoveryTests.cs` | Retain checkpoint-safe independent bootstrap and sparse native seed handling. Native source and these three test files already match candidate; do not port them twice. |
| Development activation compatibility — 4 | Core `Startup/ParameterSets/EsDailyDeploymentEffects.cs`; Core new `EsDailyDevelopmentPreparationGate.cs` in that directory; `TomasAI.IFM.LivePipeline.IntegrationTests/EsDailyDevelopmentPreparationGateTests.cs`; same project `EsDailyRolloverGuardTests.cs` | Keep Development-only saga activation behavior and binary-compatible constructor overload. This is not permission to gate unconditional snapshot capture/reporting. |
| Existing operator/API route — 2 | Core `Http/Middleware/ApiRequestPipeline.cs`; Core new `Http/Endpoints/EsDailyRolloverEndpoints.cs` | Keep current operator route/middleware mapping together, under existing environment/authorization boundaries; not invoked as a backtest input substitute. |
| Development inspection/cutover tool — 3 | `scripts/Development/EsDailyBootstrap/Program.cs`, `RolloverInspect.cs`, `RolloverStage.cs` | Keep operator functionality and explicit current-contract inspection. Do not run it or replace the historical case with current live state. |

Here Core means `TomasAI.IFM.Application.Api.Server.Core`, and Portfolio means `TomasAI.IFM.Domain.Portfolio`.

### EMA source-owner resolution

For the normal Development Core source, select main's `HostedServices/EmaRegimeWarmupService.cs`. For the selected harness CoreInfraV3 owner, retain candidate's **own** `CoreInfraV3/Overrides/HostedServices/EmaRegimeWarmupService.cs`, SHA `33a5e689649942ff4bad8022187a5ee6987cf9d095c3df11a80504ca461ed876`.

CoreInfraV3 explicitly excludes the normal EMA file. Its active override already contains the same empty/invalid/insufficient-resume fallback and checkpoint-retention behavior, plus candidate access/clock/ownership integration. There is no need to port the fallback again into that override, and copying main over it would discard infrastructure behavior. Future materialization uses these two exact existing source owners; no invented merged output/hash is claimed. Requalify behavior and package identity after the whole source recipe is materialized.

## 4. Exact active project-owner set

Select `SupervisedSdkRuntime.references.props`, not `AccessRuntime.references.props` or `SupervisedRuntime.references.props`. The ten actual project references and their source hashes are recorded in [package-selection.json](package-selection.json).

Under `TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/` select:

1. `CoreInfraV3/Core.AccessReference.csproj` → `TomasAI.IFM.Application.Api.Server.Core`.
2. `StorageInfraV2/Storage.AccessOverlay.csproj` → `TomasAI.IFM.Framework.Storage`.
3. `MessagingInfraV3/Messaging.AccessOverlay.csproj` → `TomasAI.IFM.Framework.Messaging.Nats`.
4. `ApplicationStorageInfraV2/ApplicationStorage.AccessOverlay.csproj` → `TomasAI.IFM.Application.Storage`.
5. `ManagedNative/ManagedNative.AccessReference.csproj` → selected managed native adapter.
6. `NativeControl/NativeControl.AccessReference.csproj` → selected application Backtesting control owner.
7. `Worker/Worker.AccessReference.csproj` → selected application Backtesting worker.
8. `Emulator/Emulator.AccessReference.csproj` → existing financial broker emulator owner.

Additionally select `tools/backtesting/sdk-forks/nats-3.0.1/candidate/Core/NATS.Client.Core.Candidate.csproj` and its `candidate/JetStream/NATS.Client.JetStream.Candidate.csproj`. Current live SDK source was compared against the immutable closure: all 365 recorded files match. Keep the frozen closure too; normal Development/NuGet SDK references are not replaced through this recommendation.

Retain the actual controller project `tools/backtesting/CaseControl.Host/CaseControl.Host.csproj`, RunHostV2, EpochOverlay, WorkerProtocol.V2, CaseControl and its Hosting/Persistence/LegacyBridge/WorkerBridge projects, CaseContracts, CaseAccess, CaseBindings, CasePreparation, CaseResources, CaseScheduling, CaseEquivalence, CaseSupervision and CaseCoverage/NormalBridge as source foundation. Their corresponding focused tests remain source evidence, not runtime DLLs or new passes.

Retain original overlay sources and old selectors for historical scope, but do not select the older Core/CoreInfraV2/MessagingInfraV2 or original Storage/Messaging/ApplicationStorage owner assemblies as replacements for this graph. Some later source was copied from earlier overlays; ancestry does not authorize replacing selected owners with old compiled outputs. Do not delete shared options code merely to exclude its workload.

## 5. Package roster by purpose

| Purpose | Recommended package set | Explicit exclusions/limits |
|---|---|---|
| SP02 schema/contract authoring | Existing CaseContracts and versioned schema source; shared strategy DTO boundary in Application.Contracts.Trade and required plain shared contracts; independent case/source/oracle assertions | Existing nineteen case schemas are legacy foundation, not already the new snapshot contract. No executable host, native market stack, database, private SDK integration or financial process is required to author/review contracts. |
| SnapshotDecision / StatefulSnapshotSequence | Owned CaseControl.Host; CaseControl family, CaseContracts, CaseAccess/Bindings/Preparation/Resources/Scheduling/Equivalence/Supervision, coverage NormalBridge, WorkerProtocol.V2, RunHostV2/EpochOverlay; selected reached infrastructure owners above; future shared snapshot entry and nonexecuting handoff | A project dependency may need to be present as a library without starting its service. No executable broker, native feed startup or six-month history bootstrap prerequisite. No fake financial receipt. |
| ApplicationLifecycle | Decision foundation plus rebuilt required Portfolio/Trade/contracts/event/storage financial dependencies, actual selected Emulator, real isolated authority, actual monitoring/protection and independent verifier | **Domain.Portfolio must reflect the selected new ReadRetirementAsync method**, consumed by the new Core recovery path. An older wildcard DLL is not an acceptable substitute. No lifecycle pass until SP11c/SP12b and real financial checks. |
| FeedIntegration | Reached decision/source/preparation dependencies plus ManagedNative, NativeControl, actual native host/Rust/archive assets, calendar/indicator/history owners and declared source/effect/clock profiles | Default no financial effects; actual native internal-clock coverage remains independent qualification. Explicit DailyFutures workload. |
| UI | Candidate query/publication path and separately packaged native eGui/assets; actual declared display/Outlook observations | DR1 eGui is comparison only. UI test-output folders are not deployment packages. Financial display proof requires actual receipts. |
| Research | Untouched legacy offline runner/source/reference archive; a separately packaged new snapshot/shared-C# comparison and explicit research execution adapter | No application financial mutation by default; no modeled missing facts promoted to observed-market evidence. |
| Full Development reference/rollout later | Newly attributable complete selected-source Development package/configuration set, required native/manager/scheduler/UI roles and compatibility/rollback evidence | The frozen DR1 eleven-role manifest remains unchanged. Those eleven roles are not all prerequisites for a supplied-snapshot case. No restart or promotion now. |

Exact future runtime files, configuration/discovery paths, schemas/ABIs, SDK bindings and hashes must be frozen in SP11a/b/c manifests. The roster selects what to build and qualify; it is not a claim of an existing complete runnable package. Source changes to shared strategy logic must be used by both Development and the snapshot profile, not implemented solely inside an infrastructure override.

## 6. Existing component anchors — retain, do not promote

The current final thirteen worker-owner and six controller-dependency pins are copied losslessly into [package-selection.json](package-selection.json). These are exact component evidence for the existing candidate, not hashes of the future SB1 build.

| Assembly | Existing SHA-256 |
|---|---|
| NATS.Client.Core 3.0.1.0 | `680ac98a0fba59e1976eac9802f0a2c50188b9030559af619389283675984f2b` |
| NATS.Client.JetStream 3.0.1.0 | `6520e29917441ce4babaef15b35e378af65b09d5ea09afe050abac2e2937cedb` |
| Api.Server.Core / CoreInfraV3 | `e477e9b7f421b23d4ca015b4f219431a3c5f4cf8649da55a17885157f3bc18d9` |
| Framework.Storage / StorageInfraV2 | `94f627b8ac89caf06534032beff62f4dad1051f51891cb9aea6e85244ace619a` |
| Framework.Messaging.Nats / MessagingInfraV3 | `c88523360cf548f587419c8f0d25915a1111c48d959168bd451332e70c1f252e` |
| Application.Storage / ApplicationStorageInfraV2 | `a60533e65649cc15885fc7a7b0ec813c481aec35f45c1eda0e2df2fcbb22c767` |
| RunHostV2 | `29fc591df02d4a2d0bdf792175f38bd54f4cf4bca4585fe81df78d45bbd1fb8d` |
| Backtesting / EpochOverlay | `724cf236802084ce7c0e7d31f53e2811245c300280614491b90b0ed7e6e60351` |

The saved component-test controller `CaseControl.Host.dll` is hash `339fd50a24831cd14d58b83da3ac074f6701e2e640dd3c8469f10cd5aa43eb74`; its test output path is not an accepted deployment path. Component receipts explicitly report BootstrapPackageReady=false and no normal application/full lifecycle run.

**Reject ambient package selection:** RunHostV2, CoreInfraV3 and EpochOverlay still reference a wildcard bag under `TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0/*.dll`. The selector replaces named owners, but cannot prove every remaining transitive dependency corresponds to SB1. Use those current bytes only as attributable comparison inputs where verified; future packaging must replace ambient discovery with an exact checked closure, resolve mixed/duplicate assembly identities and include rebuilt affected dependencies. No existing directory is recommended as the complete accepted SB1 runtime.

## 7. History and qualification consequences

Preserve the old prepared cache and all original raw/manifest evidence. The loader's producer fingerprint includes Core and other calculator owners. Retaining features numerically does not make the old cache identity valid after source/package changes. Freeze the selected actual producers before history qualification; then either prove exact fingerprint/load compatibility or prepare one distinct qualified cache once and reuse it with fresh trading state. Do not rewrite old cache headers, temporarily load old Core to pass, or repeatedly rebuild six months per test.

The recommendation does not reopen earlier approved financial behavior or add resilience protocols. Preserve real durable financial recovery; no replayed strategy evaluation/new entry arises from restored reporting. Development preparation gates remain in their existing activation scope and cannot become snapshot admission. Best-effort realtime evaluation, immutable snapshots and explicit unavailable states remain controlling.

## 8. What this resolves before SP02

Source choices, selected owner graph and per-file keep/reject/legacy dispositions are now specified as SB1. SP02 can use that recipe to author exact new contracts/source mappings without waiting for a native stack or historical replay. Physical materialization, compilation, transitive runtime closure, new Core/Portfolio identity, cache qualification and runtime acceptance remain later explicit implementation gates; none is falsely labeled complete here.

The next authorized source operation would materialize the recipe in a separate candidate and verify its manifests, retaining main/old candidate/DR1. That operation, builds and Development restart have not been performed. Existing work stays available; no commit or push is implied.
