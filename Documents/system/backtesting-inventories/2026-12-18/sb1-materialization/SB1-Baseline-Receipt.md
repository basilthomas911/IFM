# SB1 isolated baseline — source, packages and configuration

**Reference:** `SB1-a91d0deec37c`. **Status:** Materialized, built and configuration captured; static checks passed. Not started, deployed or runtime-qualified. SP02 remains NotStarted.  
**Checkout:** `C:/Users/basil/.codex/worktrees/ifm-snapshot-sb1/ifm`, detached at base commit `9d002d5b56ec58fd5af4730391cb492cd82e1107`. No new commit was created. The base commit alone does not identify these modified sources; use the SB1 recipe and layered manifest.  
**Boundary:** Authorized isolated materialization, compilation/static packaging and configuration inspection. No IFM application start, database access, history preparation, lifecycle testing, deployment or SP02 work.

## Source materialization

The [selected recipe](../snapshot-source-baseline/source-baseline-selection.json) was materialized in the new checkout: authenticated DR1 sources, 1,168 candidate inputs, nineteen main deltas and the pinned SDK source. The final layered set contains **19,378 files**, all matching their expected hashes at materialization. Nine initial checkout line-ending differences were corrected by copying authenticated original bytes; no algorithm or new patch was synthesized.

The normal EMA source and active CoreInfraV3 EMA override remain distinct as selected. Candidate readiness-mask corrections are preserved. No rejected main masking behavior or new snapshot implementation was introduced.

Evidence: [layer receipt](source-materialization-receipt.json), [full source manifest](materialized-source-manifest.json), SHA-256 `d288d48a6a358dc5245e4c7f26d3b2e445f0f54c085c054c1ba046df8deb1eda`.

## Built packages

All thirteen managed roles built successfully: **1,962 hashed file entries**, every entrypoint present, and no application/project source fixes needed. Paths below are relative to the new checkout. See [managed roster](managed-package-roster.json).

With the completed eGui package, the [complete package manifest](complete-package-manifest.json) contains **fourteen roles / 1,965 file entries**. A final [read-only package verification](final-package-verification.json) rehashed every entry with zero missing/mismatched files. Manifest SHA-256: `55358b13cc7df9724cca853eb2b050b5383a76b13703543101685d1230609afb`. Managed builds used .NET SDK 11.0.101; the SDK fork's declared net10 target is retained inside the net11 owner graph.

| Role | Output root |
|---|---|
| Normal Development API | `TomasAI.IFM.Application.Api.Server/bin/Debug/net11.0` |
| Fresh normal harness reference | `TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0` |
| Supervised replay host | `.artifacts/w13/overlay/TomasAI.IFM.Application.Backtesting.RunHostV2/net11.0` |
| Supervised controller | `tools/backtesting/CaseControl.Host/bin/Debug/net11.0` |
| Launcher | `TomasAI.IFM.Application.Backtesting.Launcher/bin/Debug/net11.0` |
| Manager | `TomasAI.IFM.Application.ServerManager/bin/Debug/net11.0-windows7.0` |
| Scheduler | `TomasAI.IFM.Application.ServerManager.SchedulerHost/bin/Debug/net11.0` |
| Administration | `TomasAI.IFM.Application.ScheduledTask.Administration/bin/Debug/net11.0` |
| Market-open task | `TomasAI.IFM.Application.ScheduledTask.FuturesMarketOpen/bin/Debug/net11.0` |
| Market-close task | `TomasAI.IFM.Application.ScheduledTask.FuturesMarketClose/bin/Debug/net11.0` |
| Closing-price task | `TomasAI.IFM.Application.ScheduledTask.SetClosingPrice/bin/Debug/net11.0` |
| Recovery worker | `.artifacts/sb1-recovery-worker` |
| Native market-data host | `.artifacts/rust-marketdata-package/Debug` |
| eGui native UI | `.artifacts/standalone-rust-ui/app` |

The normal reference DLL set was freshly built here; no arbitrary old binary bag was copied. The selected supervised graph uses `SupervisedSdkRuntime.references.props`. All ten selected owner DLLs match their actual outputs in both host/controller packages: **20/20 matches**, recorded in [owner checks](selected-owner-copy-audit.json).

[Coherence evidence](package-coherence.json) distinguishes normal Core `fa9800d7b98a58e53c1af9217e81e4c104e275d98a67d68e9808a99707911a76` from overlay Core `1e5a5a8382b01fa3bf905e9e17cffd5bd7506db976d9fb048e05e7f7b8e37f97`. Both use rebuilt Portfolio `051f5d8a04a8ae6df7ef31a0e10faedd5ea9a231976e054294571072125956ef`. Earlier component pins remain historical evidence, not aliases for these outputs.

Native Rust built with Rust 1.100.1, locked dependencies and the development profile in 6m04s. The published native DLL/PDB match Cargo exactly; obsolete provider DLLs are absent. Four source compiler warnings were retained without applying `cargo fix`. See [native build receipt](native-rust-receipt.json).

eGui built successfully with pinned Rust 1.97.1, locked dependencies, x86_64 Windows MSVC and static CRT flags. Its cold dependency/application build took 17m56s. The executable/symbols were staged and the existing metadata-only PE/dependency audit passed without launching the UI. See [UI build/package receipt](egui-build-receipt.json). Both Rust build caches remain private to SB1. No history preparation accounts for these compiler timings.

All build commands/logs and exact reference inventories remain in new checkout `.artifacts/sb1-build/`. These are compilation/static checks, not runtime startup, ABI or strategy acceptance.

## Source/package correspondence

Metadata-only inspection of normal Core, Trade, Portfolio and selected CoreInfraV3 checked four DLL/portable-PDB identities without executing IFM assemblies. **1,686 physical source documents** match SB1 bytes; **111 generated virtual documents** are separately classified. This is represented-source evidence for those assemblies, not every dependency or the runtime graph. See [correspondence summary](source-package-correspondence-summary.json).

## Effective configuration

Actual framework-provider inspection resolves nine managed roles and uses the manager's actual binder/UI-selection/validation methods without IFM host Build()/Start(). Package-only bindings select SB1 artifacts. Selected safe values, provider origins, input hashes and aggregate configuration fingerprints are captured; raw credential-bearing values are not persisted.

After the UI package was staged, all nine managed roles were recaptured and actual manager selection/validation succeeded with its SB1 UI executable present. The actual unchanged UI `configuration.rs` FileSettings module was compiled into an external redacting inspector, capturing **seventeen known UI keys** without executing UI/network code. Exact module/library/toolchain hashes are retained. No alternate reader was substituted.

See [effective summary](effective-configuration-summary.json), [input identities](configuration-input-inventory.json), [UI capture](effective-ui-configuration.json), [UI probe receipt](ui-configuration-probe-receipt.json) and [capture scope](Configuration-Capture-Scope.md). The full redacted managed-key record and reproducible specs remain under new checkout `.artifacts/sb1-configuration/`. Package overrides are explicit inspection-only in-memory inputs; source appsettings and user/machine environment were not edited. Sensitive-row inspection found zero unredacted credential/connection/token rows.

No case namespace, controller epoch, runtime generation, handoff token or SDK runtime profile was allocated. The [harness boundary](harness-configuration-boundary.json) is captured from actual source/contracts without invoking controller/worker entrypoints. Scheduler/admin inspection explicitly uses the built SchedulerHost settings rather than allocating a persisted deployment. Database-published catalog/session policy remains unobserved; historical DR1 evidence is not presented as current selection.

## Preservation and remaining qualifications

[Fresh original-preservation checks](original-preservation-audit.json) and the definitive [post-build audit](final-post-build-source-audit.json) passed for SB1 source19,378, main62, candidate1,168, DR1 source18,293 and DR1 package1,161 files: zero mismatches, missing files or read errors. DR1 tracked state is clean and package manifest hash remains `bcfee99230fbde89feaf52d59e4dcf6a6b239b766c04195e56044ace39943741`. The four key DLL/PDB checks were refreshed and still match.

This baseline does not establish BootstrapPackageReady/SP11a, SupervisionReady, feed integration, UI behavioral acceptance or financial lifecycle success. Snapshot contracts/operators/read models remain future work. Old history has not been relabeled compatible with the changed producer identity; no history was rebuilt.

Development and lifecycle tests remain stopped. SP02 remains NotStarted. No package was deployed into current VS Code paths, no normal SDK installation was replaced and no existing financial recovery/data owner was altered. Best-effort realtime evaluation, immutable snapshots and no operational strategy replay remain controlling requirements.

[Machine-readable baseline status](baseline-status.json) records the exact scope and phase boundary. The next work may use this compiled source/package baseline to finish SP01 compatibility assessment or begin SP02 only when separately instructed.
