# .NET 11 incremental solution migration implementation plan

Date: 2026-12-06

Status (2026-12-11): **Migration and M9 Development cutover complete.** All 309 active managed projects build with zero errors and two retained Visual Studio registration warnings. Critical qualification passes: full Storage 1,471; trade lifecycle 153; Framework Storage 87 with eight explicit optional skips; 13 container ownership/concurrency/crash-cleanup cases; nine owner/launcher cases; eight Rust candidate cases; all 67 isolated native protocol cases; and all 32 ES/Daily automatic emulator lifecycle cases. The API, Manager, market-data managed host and Scheduler are verified loading CLR 11.0.1; the Rust UI is running and responding, and the Linux backup host is healthy on 11.0.1. All 21 original storage owners are retained, including 7,575,944 byte-verified EOD spool files. PostgreSQL, Scylla and offline NATS backups completed; a full isolated PostgreSQL restore matches all 15,977,626 original event-log rows, stream/name counts, financial-schema tables and index validity. Startup is Running with eight satisfied activities and zero failures. All 76 indicators pass a further five-minute audit; futures and options monitoring remain healthy. Published strategy parameters/assignments and financial values are unchanged (observation timestamps differ). Temporary restore CPU limits returned to their original value. Original history and runtime-10 rollback packages remain preserved. Optional/live/legacy interactive profiles retain their explicit dispositions and are not counted as passing. Application Backtesting stays held; no paid data or live orders. Evidence: `.test-results/net11-storage-gate-fixes-2026-12-10/m9-final-acceptance.json`; see [qualification details](NET11-Storage-Gate-Repairs-2026-12-10.md).

2026-12-10 user sequencing update (supersedes the earlier backtesting prerequisite): proceed with .NET 11 migration preparation now; keep Application Backtesting on hold and continue strategy research through Codex/offline research. After runtime migration, verify the intended four-strategy ES/Daily implementation end to end before returning to the proposed in-memory Rust strategy architecture. Rust strategy migration and strategy-policy changes are separate work. Preserve portfolio/fund risk authorization on C#.

Current workstation: SDK 11.0.101 and .NET/ASP.NET/Windows Desktop runtime 11.0.1; global.json pins 11.0.101/latestPatch. Ordinary application and library source targets now declare .NET 11; two libraries retain an additional .NET 10 target for the original-runtime reader. Genuine .NET 10 comparison packages are retained before their dependency owners move. The old 11.0.100/11.0.0 facts below are dated baseline evidence.

M0 refresh: the 288-project source inventory predates 21 additional owned projects, chiefly backtesting/lifecycle foundations. `scripts/Verification/Export-Net11MigrationInventory.py` evaluates the 309 candidate projects under Release/win-x64 and Release/linux-x64 without building, restoring or touching databases. Evaluation is not a successful Linux build or a resolved transitive-package audit. Retain the original inventory and reconcile dispositions rather than overwriting its baseline.

Refresh execution passed all 618 evaluations with zero evaluation errors; the current main solution contains 196 managed project entries. Evaluated Windows targets: 297 net10.0, three net10.0-windows7.0, six net10.0-windows10.0.17763.0, two netstandard2.0 and one netcoreapp3.1. Evidence: `.test-results/net11-migration-2026-12-10/evaluated-projects.json`. Owner/disposition review, package-assets audit, complete baseline qualification and persistent-owner/rollback evidence remain outstanding.

Independent M1 preparation applied: global.json pins 11.0.101/latestPatch without previews; owned projects retain C# 14 while explicit project/generator settings remain intact; manual workflow SDK installation requests match 11.0.101 and retain .NET 10. Eleven serialization baseline tests pass on net10.0 after these changes, and generator evaluation preserves netstandard2.0/latest. This is toolchain preparation, not runtime-11 validation, complete M1/F5 acceptance or host promotion. Working-tree hashes are recorded in `pending-source-hashes.json`; that manifest is not a clean commit or deployment/data backup.

Native tool discovery failure reproduced on 2026-12-10: `native/DatabentoFeed.Native/build-native.ps1 -Configuration Release` exits with “CMake 3.24 or later was not found on PATH or in the latest Visual Studio installation.” Follow-up verification corrected the initial diagnosis: the tools are installed. `vswhere -all -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64` finds VS Community 2026 at `C:/Program Files/Microsoft Visual Studio/18/Community`; the normal query used by the script omits it because Installer reports isComplete=false, isLaunchable=false and canceled=1. The bundled CMake executes as 4.3.1-msvc1; the MSVC 14.51.36231 toolset, headers, libraries and developer environment scripts exist. An isolated C++20 vector/iostream program compiles, links and runs successfully through VsDevCmd, using compiler 19.51.36252. This is a discovery/registration issue, not evidence that tools were removed or require reinstalling. At that stage the repository native build was unqualified; the successful follow-up below supersedes this blocker. Evidence: `.test-results/net11-migration-2026-12-10/native-prerequisite.log` and `.test-results/native-tool-discovery-check/`.

Four-strategy follow-up gate: the existing plan and recent automatic emulator tests cover three ES/Daily implementations. The current `EsDailyStrategyKind` in `TomasAI.IFM.Application.Contracts.Reference/ParameterSets/Models/EsDailyParameterSets.cs` confirms only MorningBull, AfternoonBullFade and AfternoonBearExtension. The newer morning-bearish candidate is not represented in this closed C# policy set. Create its separate implementation/acceptance change after the runtime migration before claiming four-strategy readiness; do not add or tune it inside the framework migration. Research remains separate from application end-to-end validation.

Native verification follow-up: installed-tool discovery now prefers healthy Visual Studio instances and accepts an incomplete registration only after checking the developer environment and x64 compiler/linker/header/library files. CMake receives the selected path plus the actual Installer build version. The incomplete-registration warning remains visible. The offline C++ Release library and native test executable build successfully; CTest passes. Six discovery regression tests and all 176 offline managed Databento unit tests pass against the rebuilt C++ DLL, with live support explicitly disabled and isolated managed outputs. Evidence: `.test-results/native-build-verification-2026-12-10/`. Both previously affected managed projects now build: IntegrationTests with zero warnings/errors, and Benchmarks with zero errors and the retained Installer-registration warning. Its 100,000-record synthetic replay completes successfully. SHA-256 hashes confirm the native, unit-test and benchmark DLLs match. This clears the reproduced offline native configure/build/test failure; it does not establish live-provider, Linux or runtime-11 qualification, and does not mark M0–M9 complete.

2026-12-09 sequencing update: finish Application and Research backtesting functionality before starting this runtime migration, and evaluate its measured performance before any Rust platform migration. The current Application Release build artifacts identify SDK 11.0.101; global.json currently has no SDK version pin. The package still targets net10.0, and the running worker was verified loading Microsoft.NETCore.App/10.0.11/coreclr.dll. Preserve this distinction and the dated original baseline below. Do not change SDK/runtime targeting during the current three-round Application performance review.

## Baseline and objective

All pending work was committed and pushed to `main` **before this plan was created**:

- Checkpoint: [`b73d63c402d0e41fec8cc1caf4b61fbfa7fe3f7f`](https://github.com/basilthomas911/IFM/commit/b73d63c402d0e41fec8cc1caf4b61fbfa7fe3f7f).
- Checkpoint scope: 686 changed files covering strategy research and implementation, emulator lifecycle, startup/recovery, market data, persistence and Storage ownership.
- Most recent selected baseline: 7,674 passing tests, no failures or skips; 373 focused convention/ownership/compatibility checks are included in the full Storage run and must not be double-counted.
- Managed build: 176 projects in the previous managed filter, zero warnings/errors. Native managed host and maintenance/migration tools also built successfully. The complete main solution has 178 managed projects; two Databento test/benchmark projects retain a separate native C++ prerequisite.
- Installed SDK: 11.0.100. Installed .NET, ASP.NET Core and Windows Desktop runtimes: 11.0.0. Existing projects still target .NET 10; successful SDK 11 builds are not proof that the application has been tested on runtime 11.

Migrate every active, owned managed application, library, test, bridge and tool to .NET 11 in reversible increments. Limit changes to framework/package references, necessary build and launch configuration, and narrowly demonstrated compatibility fixes. Preserve actor ownership, bootstrap ordering, event-sourced history, schemas, transactions, wire contracts and all three ES/Daily strategy policies.

No paid market data, live orders, strategy optimization, new database schema, test-runner replacement or unrelated architectural refactoring belongs to this migration.

## Inventory and scope

The companion [source inventory](NET11-Migration-Inventory-2026-12-06.json) records **288 managed projects: 178 main-solution projects, including the IBKR vendor project, plus 110 additional non-vendor projects**. It contains declared targets, project references, package versions and preliminary dispositions. These are source declarations, not an evaluated MSBuild dependency graph.

| Scope | Baseline | Required disposition |
| --- | --- | --- |
| Main solution | 169 `net10.0`, three `net10.0-windows7.0`, five `net10.0-windows10.0.17763.0` | Retarget all 177 owned projects, preserving platform suffixes. |
| Included IBKR `CSharpNetAPI` | One `netstandard2.0` vendor project | Keep its compatibility target and public identity; verify consumption from .NET 11. |
| Additional owned projects outside the main solution | 108 .NET 10 projects, including one Windows-specific project | Include active research runners, tools, migration utilities, test support, managed interop and Rust qualification bridges. Classify archival outputs explicitly. |
| Roslyn generator | One `netstandard2.0` project | Preserve its compiler-host compatibility target; verify generation under SDK 11. Do not mechanically retarget it to `net11.0`. |
| Legacy `TomasAI.ScheduledTasks` | One `netcoreapp3.1` project | Establish whether it is used. Upgrade it and its hosting dependency if active, or explicitly retire/exclude it with evidence. It is separate from the current SchedulerHost. |
| Rust and C++ code | Native projects and Cargo targets | Keep native targets and ABI declarations stable. Rebuild/test managed hosts and native interop. Resolve the existing C++ prerequisite before claiming a complete solution build. |

Do not alter vendor samples, archived reports, recorded runtime manifests or genuine old producer fixtures merely because they contain an older framework string. Record each deliberate exception and its reason. Active generated projects are migrated by changing their generator/template, not by editing disposable output.

## Rules for incremental migration

1. **Consumers before dependencies.** A .NET 11 application can consume a compatible .NET 10 library. A .NET 10 project cannot reference a newly retargeted .NET 11 library. Move executable and test roots first, then libraries from their consumers toward shared dependencies. Apply this across the entire inventory, not only the main solution.
2. Generate an evaluated graph for Windows x64 and supported Linux builds, including conditional references, analyzer references and generated test hosts. Before retargeting a library, prove that every active project-reference consumer is already compatible. If a package forces several projects to move together, migrate that smallest consumer closure as one batch.
3. Keep shared libraries on .NET 10 temporarily. Do not introduce widespread multi-targeting. A narrowly scoped bridge may multi-target only if a real consumer cannot move in the same increment; document its removal gate.
4. Running a .NET 10 library inside a .NET 11 process already exposes it to runtime 11 behavior. Numerical and lifecycle validation therefore precedes the first host promotion; it cannot wait until the library itself is retargeted.
5. Keep C# 14 for the first runtime migration in owned application/library projects. Do not adopt C# 15 features, Runtime Async, Native AOT, trimming, new GC policies or performance rewrites. Preserve required generator/vendor language settings rather than applying an indiscriminate global override.
6. Update runtime-aligned Microsoft packages per migrated consumer closure. Do not upgrade shared package dependencies globally while incompatible consumers still exist. Independently versioned packages such as Npgsql, MessagePack, NATS, Serilog, SqlClient and BenchmarkDotNet retain their known versions unless compatibility or security evidence requires a change.
7. Retain warning-as-error behavior and existing diagnostics. Fix specific incompatibilities; do not add blanket warning suppression, disable readiness checks or weaken tests to make a batch pass.
8. Each increment has a focused commit and passing gate. Keep framework changes separate from necessary behavior adapters. Do not mix strategy tuning, schema changes or financial corrections into these commits.

## Phases and acceptance gates

Current execution: M3 is verified; M4 roots and their all-consumer build are migrated; M5 library batches and old-reader compatibility are verified. M0 owner backup/rollback evidence and the remaining M6–M9 acceptance gates are still incomplete. The pushed checkpoint and planning inventory are prerequisites, not completion of the execution gates. The working tree contains subsequent pending work, so the current baseline must record source hashes and pending changes as well as the older checkpoint; do not discard or silently commit unrelated work.

| Phase | Minimal change | Tests and evidence required to advance |
| --- | --- | --- |
| M0 — Freeze and classify | Confirm checkpoint, evaluated project graph, active/archive/vendor/fixture dispositions, environments, package families and persistent owner paths. | Inventory reconciliation; clean baseline package build; recorded baseline test counts and qualifications; complete graph and data-owner manifest. |
| M1 — Toolchain and launch preparation | Pin SDK 11.0.101 with a deliberate servicing roll-forward policy; retain C# 14; prepare framework-aware launch/package resolution while defaults remain .NET 10. | Existing .NET 10 build/tests and F5 path checks still pass; no runtime or data-owner changes. |
| M2 — Runtime compatibility pilot | Add an isolated .NET 11 comparison/test root referencing unchanged .NET 10 libraries. Add only compatibility fixes justified by a reproducible difference. | Numerical, replay, serialization/hash, configuration and failure/shutdown comparisons against a genuine .NET 10 control. |
| M3 — First application/tool slice | Retarget a low-risk, non-trading executable and its tests, with its directly required Microsoft packages. Use isolated output and fixtures. | Restore/build/test on runtime 11; verify process exit, logs, artifacts, configuration and rollback to the original package. |
| M4 — All active executable and test roots | Retarget remaining API, native managed host, workers, SchedulerHost, Server Manager, WPF UI, research/tool/bridge roots and tests. Include the active legacy scheduler if retained. Move only necessary library closures early. | Every root runs under its intended runtime; API/host startup, native interop and desktop smoke tests; no unsupported .NET 10-to-11 references; existing libraries may remain net10 temporarily. |
| M5 — Libraries in dependency-safe batches | Retarget application/domain libraries and then eligible shared/framework/contracts dependencies, using the evaluated consumer frontier rather than a blind layer-name order. | Build all consumers after every batch; affected tests; event identity and cross-runtime replay; same SQL and transactional behavior. |
| M6 — Package and compatibility completion | Finish Microsoft 11.0.x package alignment; verify generator/vendor compatibility; close every active outside-solution project and every temporary bridge/disposition. | Restore/assets audit; generator tests; MessagePack/JSON golden compatibility; Windows and Linux build evidence; explicit exception register. |
| M7 — Developer, deployment and manual CI completion | Finish remaining TFM paths, Docker/runtime images, distribution packages and manual workflow SDK setup. | F5/managed-launch checks, framework-dependent/self-contained publish checks where used, container smoke tests and on-demand CI; no automatic push/PR triggers added. |
| M8 — Release qualification | Freeze one coherent candidate and run the full applicable discovered regression inventory on .NET 11. | Mandatory baseline cohorts plus new migration tests pass; startup and restart recovery, all ES/Daily emulator cases, database/financial/replay consistency and native/UI qualification. |
| M9 — Controlled emulator cutover and rollback proof | Stop and fence writers, back up owners, launch the coherent .NET 11 package against the same explicit data owners, and verify rollback compatibility. | Verified runtime 11, healthy bootstrap/monitoring, preserved parameter assignments and history, no duplicate fills/journals, and successful rollback rehearsal in isolation. |

### M0 — Exact inventory, baseline and data owners

- Resolve `TargetFramework(s)`, platform suffix, `OutputType`, test status and references with MSBuild for each supported configuration. Source filename conventions are not sufficient to identify executable/test roots.
- Every inventory item receives an owner and one disposition: migrate, retain as a documented compatibility dependency/fixture, archive, or retire. An unclassified active project blocks completion.
- Keep the included IBKR library and source generator on compatible .NET Standard targets. Old event-identity producer fixtures may intentionally remain on .NET 10 to test old-to-new replay; distinguish those from active tools that must migrate.
- Identify all Microsoft package references, actual resolved transitive versions, shared-framework assemblies, analyzers and source generators. `Directory.Packages.props` currently contains only FluentAssertions; most package versions are inline. Do not combine migration with a central-package-management conversion.
- Inventory default paths derived from `AppContext.BaseDirectory`, content root, current directory, environment and LocalApplicationData for every executable.
- Capture current parameter-set versions/assignments, ES/Daily strategy guards, emulator account identity, financial read models, persistent journal identities, schema/catalog hashes and source manifests. Read-only production observations are evidence, not a license to mutate development stores during tests.
- Retain reproducible package binaries, SDK/runtime identities and test results outside the source tree. Record baseline commit, OS/architecture, configuration and actual loaded runtime for every result.

### M1 — Minimal toolchain and path changes

- Pin `global.json` to SDK 11.0.101 with `allowPrerelease: false` and an explicit policy such as `latestPatch`. CI and developer tooling must agree. Keep .NET 10 runtime/SDK support available for controls and intentional legacy fixtures.
- Update the manual workflows' SDK installation in this same toolchain increment so the new SDK pin does not break their existing .NET 10 jobs. Match the pinned feature band rather than installing only a different latest feature band. Runtime/container/path promotion is completed in the later owning phases; workflow triggers remain manual.
- Apply the C# 14 setting only where appropriate to owned projects. Preserve source-generator/vendor compatibility settings. SDK 11 already compiled the baseline, so the aim is to avoid an additional language-version migration when TFMs change.
- Inspect `Directory.Build.props`, VS Code launch/tasks, development start/stop scripts, Server Manager process definitions, worker assembly paths and temporary-project generators.
- During mixed-target phases, resolve the actual framework per executable, or update its explicit paths in the same batch as that executable. One global `net11.0` output path is incorrect while some roots remain on .NET 10.
- Keep tests/builds in independent artifacts directories. Finish builds before running tests that load those outputs; do not overwrite running development packages or active test assemblies.

### M2 — Compatibility gate before host promotion

Use the same recorded inputs, clocks, seeds, initial database state, configuration and cost/fee rules for both runtimes. Run the baseline using a genuine .NET 10 runtime and the candidate using .NET 11; record `FrameworkDescription`, runtimeconfig and loaded dependency versions. Do not use a roll-forward override and then label both runs as different runtimes without verifying them.

Feed conversion/rounding comparisons from runtime or recorded values so that a shared SDK's constant folding cannot accidentally turn both runtime tests into the same precomputed result. Test constant-folding behavior separately when explaining compiler differences.

| Boundary | Required comparison | Allowed implementation response |
| --- | --- | --- |
| `double`/`float` to `decimal`, reverse conversions and floating-point rounding | ATR/ADX/RSI/VWAP and regime inputs, ITI thresholds, strategy entry/exit decisions, tick quantization, risk amounts, financial metrics and canonical hashes. Include midpoint, sign, zero, overflow and near-threshold cases. | Small adapters at demonstrated boundaries with explicit precision rules and tests. Preserve established trading/financial behavior for this migration. |
| Stored event/snapshot and wire data | Read old MessagePack/JSON snapshots and archives on .NET 11; compare event identities, keys, schema versions, original bytes, typed values, hashes, receipts and idempotent retries. Test .NET 10 readers against representative .NET 11-produced records for rollback. | Fix a serializer/configuration boundary only if necessary; retain contract identities and package format versions. |
| Background service failure and shutdown | Fault each relevant worker; check exit code, supervisor recovery, shutdown ordering, resource disposal, cancellation, leases, producer draining and transaction rollback. | Correct handling of changed host exception propagation. Do not suppress the failure or change a stop policy to `Ignore` merely to pass. |
| Configuration and DI | Missing/null/empty environment values, chained configuration where used, binding, credential lookup, service scope disposal and same-database guards. | Normalize only values whose established contract requires it. Preserve deliberate empty overrides and report invalid required settings. |
| HTTP, generated APIs, desktop and FFI | Health payloads, request parsing/pagination, OpenAPI tooling where used, HTTP clients, source generation, C# to Rust/C++ buffers and callbacks, WPF/WinForms lifecycle. | Targeted compatibility correction; no UI redesign or native ABI change. |

Specific initial review sites include `RegimeDiscoverySignalCacheAdapter`, `FuturesBbAccumulator`, `VolatilitySeriesConstructor` and `FundPerformanceMetricsCalculator`. Integer casts are not automatically affected, and decimal `Math.Round` overloads are not the floating-point rounding change. Classify actual operand types before editing code.

The API explicitly configures `BackgroundServiceExceptionBehavior.Ignore`; the .NET 11 `StopHost` change must be assessed against each host's actual policy. Preserve the agreed policy and test the native host, scheduler and failure/recovery paths independently.

Default acceptance is exact equality for economic outputs, decisions, stable identities and canonical hashes. An analytic tolerance needs an existing documented contract and proof that it cannot change decisions or persisted identity. Do not overwrite golden expectations simply to accept new results. Preserve old compatibility behavior where necessary with the smallest tested change; adopting different numerical/business behavior requires a separate versioned decision after this migration.

Control nondeterminism explicitly. Normalize only documented non-business envelope/telemetry fields such as a new process boot identifier when appropriate; never discard event facts, financial amounts, business timestamps or hashes to hide a difference. SDK-hosted constant folding can already differ independently of runtime targeting, so preserve a trustworthy baseline and distinguish compiler effects from runtime effects.

### M3–M6 — Valid project and package waves

1. Select a small executable/test root with only compatible net10/netstandard references. Retarget it to `net11.0`, retaining any Windows suffix, and align its directly required runtime-family packages.
2. Restore and inspect actual selected assets. Fix package downgrade/conflict diagnostics by migrating the smallest affected consumer closure; do not silently force one global package version over incompatible projects.
3. Apply the slice to remaining active executable and test roots throughout the repository, including migration tools, research runners, Rust qualification bridges, generated-host templates and contract-fixture tools. Compiling a tool is allowed; executing a financial repair/migration mode is not a test substitute.
4. For a library candidate, compute reverse project-reference consumers. All active .NET 10 consumers must first migrate or be in the same valid batch. A netstandard compatibility producer fixture cannot gain an incompatible project reference just because its test harness now uses .NET 11.
5. Retarget eligible libraries in small graph-derived groups. Keep namespaces, public types, assembly identity policy, MessagePack keys, event write identities, configuration keys and schema definitions unchanged.
6. Complete runtime-aligned `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` 11.0.x references, including test hosting and Windows-service packages. Reassess appropriate System package pins and security advisories individually; do not turn unrelated package versions into “11” mechanically. Preserve explicit security fixes.
7. Verify third-party packages at their existing versions first. MessagePack, Npgsql, NATS, SqlClient, Serilog, Simple Injector, test adapters and BenchmarkDotNet have independent versioning. Upgrade only when a specific compatibility/security requirement is established, in a focused commit with regression evidence.
8. Keep VSTest/xUnit runner behavior during this migration. Adopting Microsoft.Testing.Platform or a new xUnit major is a separate change. Check that TRX, hang diagnostics, filters, test discovery and expected case counts work under SDK/runtime 11.

Each batch records projects/TFMs/packages changed, its reverse-consumer closure, compatibility fixes, builds/tests, exact runtime evidence and its rollback commit/package. Shared/provider libraries are not moved first merely because they are low-level.

### M7 — Launch, packaging, platform and CI completion

- Cover `.vscode/launch.json`, tasks/start scripts, Server Manager configuration, scheduler publishing, API worker paths, native-host preparation scripts, benchmark generators, research tools and source that writes temporary `.csproj` files.
- Change current active `net10.0` references deliberately. Keep archived output and original baseline manifests immutable. Add a source/configuration scan with a reviewed allowlist for intentional net10/netstandard compatibility artifacts.
- Preserve Windows target suffixes and supported platform/RID policies. Local .NET 11 Windows Desktop runtime is installed; verify the same dependencies in deployment and CI. No MAUI workload is implied by the current solution.
- Update `TomasAI.IFM.Api.DatabaseBackup.Host/Dockerfile` SDK and ASP.NET runtime image version from 10.0 to 11.0. Verify supported tags/base OS, PostgreSQL tooling, locale/native libraries, permissions, volume ownership and health endpoints before promotion.
- Framework-dependent deployments need the relevant .NET/ASP.NET/Windows Desktop 11 runtimes. Self-contained packages must be republished with the correct runtime assets. Do not infer deployment readiness from the SDK installation on this workstation.
- Verify .NET 11 CPU/OS support on every deployment host/runner, not only the development machine. Retain native architectures and ABI. Resolve the existing Visual Studio C++ prerequisite for the Databento test/benchmark projects, or explicitly retire those projects in a separate approved change; a filtered managed build is not a complete solution build.
- Update manual workflows to install SDK 11. Keep SDK/runtime 10 available where comparison/legacy fixture tests require it. Preserve `workflow_dispatch` and current on-demand behavior; do not add push/PR/scheduled automation as part of this migration.
- Keep market-data spending controls at zero for migration qualification. Native source changes are allowed only for a demonstrated interop compatibility problem, with focused native/managed tests.

### M8 — Full release qualification

Discover test projects and required manual/opt-in suites from the evaluated inventory. The baseline cohort is a minimum, not proof that every repository suite was previously executed. Compare discovered case names/counts so that fewer discovered tests cannot masquerade as success.

| Mandatory cohort | Baseline cases | Required .NET 11 evidence |
| --- | ---: | --- |
| Full Storage integration | 1,348 | All pass; root-file/context conventions, opaque history, migrations on disposable databases, snapshots/replay, bindings, commit/rollback, concurrent writes and lease/restart safeguards. |
| Framework.Storage units and schema/transaction integration | 414 + 4 | All pass; pooling, fragmented/truncated payloads, SQL resources, additive schema behavior and transaction integrity. |
| Serialization and payload/durability integration | 11 + 7 | All pass; original formats, owned buffers, WAL corruption/retry and restart compatibility. |
| Storage, Reference, Trade, SystemAdmin, MarketData, Analytics and Portfolio units | 12 + 311 + 2,620 + 457 + 328 + 1,526 + 611 | All pass, including the hash-pinned recorded NoTrade replay with its exported local inputs. |
| ES/Daily emulator lifecycle | 25 | All strategies, entry variants, target/stop/cutoff, shortened session, pressure acceptance/rejection, source loss and rollover pass. Rejection cases intentionally open no trade. |
| New migration-specific comparisons | Additional | Both-runtime numeric, replay/rollback, configuration, shutdown/failure and launch-path tests pass. |

The baseline total is **7,674 distinct selected cases**. The focused 373-case convention/mapping/logging run overlaps full Storage and is not added again. Preserve logging event IDs, templates, levels, structured values and exceptions. Verify all 26 SQL catalogs remain unchanged unless a separately approved task changes them.

Also run all other applicable discovered suites affected by migration: API and NATS contracts, backend market-data recovery/seeding, financial reconciliation, emulator, scheduler pipes, source generators, desktop UI and Rust managed/native interoperability. Keep provider/live/platform opt-in requirements visible. A skipped mandatory migration check blocks release; an explicitly inapplicable/optional suite is recorded as such and never described as passing.

Confirm that readiness is established by real bootstrap, feeds and qualified indicator seeds before business processing. Cover worker faults, recovery reasons clearing, subscription handoff, NoTrade persistence, journal replay, cancellation, shutdown and restart. Reconcile cash, P&L, positions, reserves, parameter versions and fills after every restart cycle. Existing actors must not gain startup business processing.

No fixture may point at the development database, production NATS subjects or live execution account. Use isolated databases/brokers and the existing test-scope fencing. Run required database/large-replay/native suites in controlled concurrency so that resource contention does not corrupt qualification or interrupt development.

### M9 — Writer-fenced emulator rollout and rollback

**A target-framework path change is also a data-owner risk.** A new `bin/.../net11.0` directory can otherwise create an empty emulator ledger or new history store and appear to lose history.

1. Build and qualify a complete candidate package in a separate directory. Freeze its deployment manifest and hashes; verify the intended runtimes for API, native managed host, scheduler and desktop hosts.
2. Resolve every persistent/configuration owner to an explicit absolute path before launch. Preserve established content root, configuration, emulator ledger, history, actor journals/mailboxes, raw futures storage, recovery receipts, caches/checkpoints and account/session lineage.
3. Pay particular attention to `TradeBroker:Emulator:LedgerPath`, which defaults under `AppContext.BaseDirectory`. Passing `--contentRoot` alone does **not** preserve all application-base-relative owners. Use the existing owner-path evidence/export facilities and source inventory to prove every owner.
4. Preserve current published ES/Daily parameter references, failure filter/morning guard, fund/portfolio/account assignment, environment and one-contract sizing policy. Do not publish a new strategy version solely to move the CLR runtime.
5. At an agreed maintenance point, stop the managed development session and verify all owned writers have exited and old intake/leases are fenced. Do not run old and new writers concurrently against the same owners. Keep originals and a consistent local backup/restore point; avoid unnecessary bulk copies of immutable market archives.
6. Launch the coherent candidate with existing ownership and emulator-only execution. Verify loaded runtime 11 and deployment identity, bootstrap completion, all required indicator seeds, scheduler control, actor/projector readiness, monitoring and strategy assignment. Observe beyond the normal monitor cycle.
7. Use recorded data and a controlled clock in isolation to prove full open/close/restart/reconciliation for all three strategies. During market closure, distinguish healthy scheduled standby from live delivery. Live-feed verification requires an actual permitted market-open observation; do not force healthy status or invent freshness. No live orders or paid data.
8. Compare before/after data and financial evidence. Investigate any new ledger, missing history, changed source owner, mismatched parameter reference, unexpected event hash, duplicate command/fill/journal or reserve discrepancy before enabling emulator entry intake.

Rollback is rehearsed on isolated copies before development promotion. Stop/fence candidate writers and return to the preserved .NET 10 package with the same explicit owner paths. Prove the .NET 10 reader can replay representative records written by the candidate; restore leases/consumer ownership through normal recovery. Never reset journals, delete original tables, rewrite historic events or reverse legitimate financial history as a shortcut. If a candidate unexpectedly writes incompatible data, fence it and use the recorded restore/reconciliation procedure rather than launching an old writer blindly.

## Completion criteria and stop conditions

- Every active owned project in the evaluated inventory targets .NET 11; compatibility targets and archived/retired items are explicitly accounted for. No accidental net10 consumer references a net11 dependency.
- Supported Windows and Linux packages build, publish and start with the intended runtime. A complete solution claim includes resolution of the known native prerequisite, not just the prior filtered build.
- Microsoft package families, generators, native interop, launch paths, generated projects, container images and manual workflows are verified. No unreviewed active hard-coded net10 paths remain.
- All mandatory applicable suites and new compatibility comparisons pass with accurate discovery/counts; exceptions/skips are visible and never converted into green tests.
- Schema, persisted identity, serialization, canonical hashes, transactional safeguards, business results, actor/bootstrap ownership and parameter sets are preserved. Development owners and originals remain recoverable; rollback is demonstrated.
- Migration closes without strategy tuning, live orders, paid data, new automatic CI triggers or unrelated source refactoring. C# 15 features and performance experiments can be separate follow-up work after the runtime migration is accepted.

Stop the affected increment for a concrete dependency incompatibility, unexplained numerical/business difference, replay/hash or financial mismatch, failed mandatory test, missing required native toolchain, incompatible deployment environment, unclassified required project, unfenced writer or unsafe data-owner mapping. Record the exact project/input/failure and smallest remedy; continue independent safe preparation. Completing one phase is not a blocker and does not end an authorized full implementation.

## Reference guidance

- [Microsoft: migrate ASP.NET Core 10 to 11](https://learn.microsoft.com/en-us/aspnet/core/migration/100-to-110?view=aspnetcore-11.0).
- [Microsoft: .NET 11 compatibility changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/11).
- [Decimal/floating-point conversion changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions).
- [Floating-point rounding changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/math-round-digits).
- [Host shutdown and background-service failure changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/ihost-runasync-stopasync-throw-backgroundservice-failure).
- [Configuration empty-string precedence](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/chained-configuration-empty-string).
- [Minimum hardware changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements).
