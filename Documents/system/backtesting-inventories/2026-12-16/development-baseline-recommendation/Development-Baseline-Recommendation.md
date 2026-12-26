# Recommended development baseline DR1

16 December 2026 — recommendation only; application files unchanged and testing stopped.

Use **main `5f41cce587fab9de6b7c5f20750502bebcf20ccf` plus exactly the 18 files from the verified `20261215-review-fixes/source-v2` snapshot**. Exclude every other pending change. The resulting reference is **`DR1-faa42a0360e0`**, recipe SHA-256 `faa42a0360e0b576b71f73e7747b243b2fcf4887a4143122086d6881e670ff18`. This selects the financial correctness fixes already covered by historical regression/lifecycle evidence, preserves interrupted-attempt evidence, and leaves later UI and readiness-masking work outside the development reference.

The recommendation resolves which source to use. It does not create a commit/worktree, accept the effective development configuration, or establish a runnable qualified package. W00 remains blocked on materialization/package/configuration acceptance. W02 has not started.

## Keep these exact source versions

The archived inventory's base commit matches HEAD. All 18 archived files pass byte-count and SHA-256 checks; 16 current files match, and the two suite drivers differ only in later UI-gate additions. File identities and archived absolute paths are recorded in [source-selection.json](source-selection.json). Every other tracked file comes from HEAD, including the previously committed execution-model fix missing from installed development binaries. Untracked files are excluded unless listed here.

| # | Source override | Version to select |
| ---: | --- | --- |
| 1 | `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyPaperOwner.Monitor.cs` | Working bytes match frozen snapshot |
| 2 | `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyPaperOwner.cs` | Working bytes match frozen snapshot |
| 3 | `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyPaperRoute.cs` | Working bytes match frozen snapshot |
| 4 | `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailySubscriptionOwnershipVerifier.cs` | Working bytes match frozen snapshot |
| 5 | `TomasAI.IFM.Application.Backtesting.RunHost.UnitTests/SingleActorSubscriptionOriginalSourceTests.cs` | Working bytes match frozen snapshot |
| 6 | `TomasAI.IFM.Domain.Portfolio.UnitTests/Execution/EsDailyExecutionHistoryTests.cs` | Working bytes match frozen snapshot |
| 7 | `TomasAI.IFM.Domain.Portfolio/Execution/EsDaily/Persistence/EsDailyExecutionEventStore.cs` | Working bytes match frozen snapshot |
| 8 | `TomasAI.IFM.Domain.Trade.UnitTests/RealtimeDelivery/WorkflowPublicationRecoveryTests.cs` | Working bytes match frozen snapshot |
| 9 | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/Actor/IIntrinsicTimeStrategyWorkflowCommandContext.cs` | Working bytes match frozen snapshot |
| 10 | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/Actor/IntrinsicTimeStrategyWorkflowCommandContext.cs` | Working bytes match frozen snapshot |
| 11 | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/ExecuteIntrinsicTimeStrategyWorkflow.cs` | Working bytes match frozen snapshot |
| 12 | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/RedispatchCurrentStrategyPipeline.cs` | Working bytes match frozen snapshot |
| 13 | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Realtime/Actor/IEsDailySubmissionRoute.cs` | Working bytes match frozen snapshot |
| 14 | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Realtime/WorkflowPublicationDelivery.cs` | Working bytes match frozen snapshot |
| 15 | `scripts/Backtesting/New-QualificationAttempt.ps1` | Working bytes match frozen snapshot |
| 16 | `scripts/Backtesting/Verify-AfternoonLifecycles.ps1` | **Use archived pre-UI version** |
| 17 | `scripts/Backtesting/Verify-EightSingleActorLifecycles.ps1` | **Use archived pre-UI version** |
| 18 | `scripts/Backtesting/tests/test_qualification_attempt.py` | Working bytes match frozen snapshot |

The 14 recovery/history files form one dependency unit: keep the receipt restoration interface, implementation, durable journal classification, command-context access, expiry/interruption protections, original reservation/outcome/grant lookup, owner/monitor/verifier callers and their three regression test files together. Restoring a receipt authenticates original durable facts without placing another order. These are real development financial correctness changes, not harness-only modifications. They do not make realtime ITI intent durable.

The remaining four files retain qualification orchestration and interrupted-attempt preservation. Use the archived Afternoon and Eight driver files in full; do not approximate them by manually removing selected current lines. This retains the earlier financial-only acceptance scope, not an assertion that UI parity passed. The helper's retry preservation is not proof of complete crash-safe resume for every suite/control path; W03b/W10 still own those contracts.

Existing logs record 42 execution, 25 financial and 50 RunHost tests passing, plus 389 Python tests run with 17 skipped. The historical eight-case financial proof records all eight passing. These justify retaining this candidate; they are not new tests or proof that every source/build/configuration input was frozen.

## Reject these changes from the baseline

- `TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/Model/StrategyWorkflowStageReasons.cs` — HEAD
- `TomasAI.IFM.Domain.Trade.UnitTests/RealtimeDelivery/WorkflowReadinessOutcomeTests.cs` — Excluded untracked addition
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/FailRegimeDiscovery.cs` — HEAD

For the two tracked files, choose HEAD content. Omit the untracked readiness test. Required configuration being absent must remain a visible failure, and the harness must populate the correct inputs/preparation. No revert or deletion was performed.

## Preserve these changes outside the reference

- `TomasAI.IFM.Application.Api.Server.Core/HostedServices/MarketOutlookConsolePublisher.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost.UnitTests/BacktestingOutlookProjectionTests.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost.UnitTests/HappyWorkflowQualificationTests.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost.UnitTests/ReplayMarketOutlookConsoleCompositionTests.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost.UnitTests/ReplayVxMarketHistoryTests.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/BacktestingMarketOutlookWire.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/BacktestingReadonlyPublications.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/Charts/BacktestingChartComposition.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/Charts/BacktestingMarketChartProjectionReader.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/ReplayApplicationHost.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/ReplayApplicationPreset.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/ReplayHappyWorkflowQualification.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/ReplayMarketOutlookConsoleComposition.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/ReplayVxMarketHistory.cs`
- `TomasAI.IFM.Application.Backtesting.RunHost/ReplayWorkerRun.cs`
- `TomasAI.IFM.UI.Rust.eGui/src/backtesting/observation.rs`
- `TomasAI.IFM.UI.Rust.eGui/src/main.rs`
- `TomasAI.IFM.UI.Rust.eGui/src/strategy/strategy_workspace.rs`
- `scripts/Backtesting/Collect-BacktestingApplicationOriginals.py`
- `scripts/Backtesting/Prepare-ReplayVxCompanion.py`
- `scripts/Backtesting/Verify-HappyWorkflowUi.py`
- `scripts/Backtesting/tests/test_vx_companion.py`

This is 22 deferred files, alongside 18 kept frozen versions and three rejected changes: all 43 original paths are accounted for. The bounded console history, appended messages, normal Outlook formatter, chart time conversion and fuller explanations have useful intent but need the planned contracts and actual UI qualification. In particular, the generic last-actor reason is not definitive submission proof, and the UI gate currently accepts any explained NoTrade. Those require rework under W09/W11 rather than baseline adoption. The synthetic shifted VX companion remains explicitly synthetic and must not satisfy analytical VX requirements. No pending work is discarded.

## Exact package selection

**Select no existing package as the new development reference. Build one coherent DR1 set later from the selected source.** The installed development API set is older and lacks the selected fixes. The current Backtesting worker contains rejected masking/shared UI work and an older RunHost than current source. Its 68 managed DLLs match the historical worker manifest in 63 cases and differ in five: `TomasAI.IFM.Application.Api.Server.Core.dll`, `TomasAI.IFM.Application.Backtesting.RunHost.dll`, `TomasAI.IFM.Application.Backtesting.Worker.dll`, `TomasAI.IFM.Application.Contracts.Trade.dll`, `TomasAI.IFM.Domain.Trade.dll`. The historical 68-DLL list alone is not a preserved complete runnable package. Local bin outputs are not substitutes for a complete attributable package.

Use a future isolated checkout at `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm`; this path is proposed and has not been created. Keep all reference binaries under its normal relative package layout so existing root-based UI selection remains valid. Use the existing development task sequence and its normal behavior; packaging/path changes are operational bindings, not strategy substitutions.

| Role | Proposed executable | Build profile |
| --- | --- | --- |
| DevelopmentApi | `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm/TomasAI.IFM.Application.Api.Server/bin/Debug/net11.0/TomasAI.IFM.Application.Api.Server.exe` | Debug / net11.0 |
| NativeMarketDataHost | `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm/.artifacts/rust-marketdata-package/Debug/TomasAI.IFM.Application.MarketData.Host.exe` | Managed Debug + native development profile |
| ServerManager | `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm/.artifacts/rust-marketdata-development/Manager/IFMServerManager.exe` | Debug / net11.0-windows7.0 |
| SchedulerHost | `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm/.artifacts/scheduled-tasks/development/Host/TomasAI.IFM.Application.ServerManager.SchedulerHost.exe` | Debug; verify exact entrypoint from project output |
| StandaloneEgui | `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm/.artifacts/standalone-rust-ui/app/TomasAI.IFM.UI.Rust.eGui.exe` | Rust development / x86_64-pc-windows-msvc |
| PreparationLauncher | `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm/Preparation/Launcher/TomasAI.IFM.Application.Backtesting.Launcher.exe` | Debug; proposed isolated handoff package, default preparation currently uses StackOwnership/Launcher |

The preparation-launcher location is an explicit packaging requirement: the existing preparation script currently builds its launcher into shared `StackOwnership/Launcher`. Do not run that default script and assume isolation. Review the launcher handoff and generated Manager/API/MarketData/UI/Scheduler paths first; preserve existing development storage/content-root owners. `Prepare-NativeAcceptance.ps1` already accepts API/Manager source/content-root overrides, while UI selection remains root-relative. These constraints are documented rather than changed here.

Use the SDK policy in `global.json` (11.0.101 with latestPatch roll-forward), Rust eGui's pinned 1.97.1 toolchain and locked Cargo inputs. Record the actually selected market-data Rust compiler/toolchain, managed restore graph, native ABI/assets, all package files, PDBs and generated launch bindings. A toolchain lock/central package file alone does not freeze the full restored dependency graph. Future package hashes cannot be honestly supplied before building; the package manifest therefore says BuildRequired, not Accepted.

Do not copy selected DLLs into installed folders, launch the proposed packages, change existing VS Code defaults or use Backtesting workers as development API binaries. W13a will separately package harness bootstrap composition from the same reference plus reviewed harness changes. Its strategy/domain assemblies must remain attributable to the selected reference; full parity remains an acceptance obligation.

## Remaining baseline acceptance gates

1. Materialize DR1 source exactly and assign an immutable commit/package identity. Record checkout filters and all build inputs; this report's logical source manifest is not an actual Git commit or checkout.
2. Resolve the effective provider/environment layers and published profile/assignment/generation versions. Preserve credential provenance privately; do not infer the configuration from JSON alone. The assessment's configuration comparison remains provisional.
3. Produce the coherent package set, verify source/PDB/native/package and generated path correspondence, and preserve the old packages/evidence. A package build is separate from starting the application or running tests.
4. Keep compatibility blockers visible. Selecting DR1 does not remove missing workflow preparation, reduced ES/VX/API coverage, clock/effect gaps or UI proof obligations. Do not mark W00/W01 Ready or move into W02 implementation until the relevant baseline gates are explicitly closed.

[All 43 decisions](change-decisions.json), [exact logical source files](logical-source-manifest.json), [package recipe and constraints](package-selection.json), [historical worker comparison](historical-worker-comparison.json), [existing evidence hashes](evidence-links.json).
