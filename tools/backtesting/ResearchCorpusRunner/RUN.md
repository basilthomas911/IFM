# Run the four-strategy C# research component

The preserved baseline was built at the isolated candidate root with `dotnet build tools/backtesting/ResearchCorpusRunner/ResearchCorpusRunner.csproj --no-restore --nologo -o .artifacts/research-parity/corpus-runner-v13`. This is historical provenance: do not rebuild into that existing directory. A current source build must select a new, never-used output directory and capture its own pins.

The preserved first actual diagnostic used:

```powershell
dotnet .artifacts/research-parity/corpus-runner-v13/ResearchCorpusRunner.dll .artifacts/research-parity-v15/session-manifest-v2.json 58491f93005182ed072ad6f43c28e3b06cde4a23b6721859a1c9db50980b9b18 .artifacts/research-parity-v15/current-candidate-model-declaration-v1.json 477c9d63c7f5b56a9e41557a8a364409427628429c8914a88df48193da982587 .artifacts/research-parity-v15/source-signal-creation-model-supplement-v1.json 6ebee1b8750794cf009e75d20e2fa6da862ee6acb7397a642f31efbc4f61b897 .artifacts/research-parity/corpus-four-session-v2 '2024-12-04,2025-02-27,2025-01-03,2024-12-18'
```

That output already exists and must not be reused. Every successor uses a new output directory. Dates select whole original sessions; accepted trades and expected signal/fill rows are not runtime inputs.

Observed baseline: on 2024-12-04 source row 49,266 the actual shared workflow produced four snapshots and 20 decisions in 564.5463 ms. Morning Bull/Bear reported missing native waves in Regime; afternoon targets correctly reported outside their windows. The complete 748,697-byte trace was retained and processing stopped before the remaining sessions. This is evidence of an initial-native-wave compatibility gap, not four completed lifecycle successes.

Evidence: `.artifacts/research-parity/corpus-first-group-evidence-v1/receipt.json`. Each `run-bindings.json` records actual loaded source/Core/Domain/model/runner hashes and MVIDs, pinned source manifest, base model and creation supplement. Later source builds and reruns use successor evidence.

The component uses fresh $100,000 capital and fresh trading/claim state per session. It opens no financial host or development UI. It does not qualify an owned profile, Q12 or continuous 499-session account curves. Full-corpus execution follows a healthy bounded four-session result and explicit resolution of compatibility gaps.


## Preserved workflow baseline before metadata integration

The newer coherent run used `.artifacts/research-parity/corpus-runner-v15/ResearchCorpusRunner.dll` and wrote `.artifacts/research-parity/corpus-four-session-v3/`. Its actual runtime modules and immutable source/model pins are recorded in `run-bindings.json`. Preserve those existing outputs.

The initial known-no-wave case is now an explained No Trade. The run processed 121 actual groups, 484 snapshots and 2,420 decisions before stopping at source row 217,834 on a genuine missing quote-generation field in Order Composition. Its trace is 107,556,060 bytes. It had reached 200,000 raw rows and 106 groups in 66.6 seconds. Zero complete sessions are claimed. The model-only quote-generation correction subsequently passed 18 focused checks, revealing the next missing mandatory input: an authentic contract last-trading timestamp. No long workflow rerun followed that correction.

An independent source-only C# probe proves a separate trigger-contract gap: at raw row 112,351, price 6086.25 first crosses the selected .25-of-10-point wave milestone, but neither native clock emits an ITI event. The last Bull anchor is 6085.75 and its genuine band is two points; the half-point move produces no native event. The next ITI sees the first milestone as already missed. The legacy research engine evaluated its entry logic on every raw observation. No additional ITI, later entry, trigger suppression or rule change has been introduced to force parity.

Decision proposal: `C:/repos/IFM/Documents/system/ES-Daily-Strategy-Data-Snapshot-Research-Trigger-Decision-v1.md`. Trigger/entry-timing changes and the full 499-session run remain stopped pending that decision. At this earlier baseline genuine contract-definition data was also missing; the data-only integration below now resolves that dependency. This is a qualified compatibility blocker, not a successful four-session result.

Closure evidence: `.artifacts/research-parity/corpus-diagnostic-closure-v1/receipt.json`. Source-only cadence evidence: `.artifacts/research-parity/source-cadence-probe-v1/actual-source-cadence.json`. Development, financial hosts and financial lifecycle tests remain stopped; DR1/SB1 and all frozen legacy references are preserved.

## Authentic definition integration (data-only)

Historical metadata is now independently integrated. The CLI requires the genuine V3 supplement as a separate pinned argument; the source manifest/helper remain unchanged. It reads the supplement once before session loops, retains all nine owning V3 records and their Draft review state, and uses the existing Core future-definition projection once per session to bind all four target policies. Publication availability remains an explicit model based on the archived provider receive timestamp, not a claimed live catalog receipt. Each target also retains `Research.AuthenticDefinitionAvailability.v1` with the supplement hash, exact modeled-availability provenance and observed-live-publication=false. There is no per-trigger definition I/O or expiry inference.

Accepted data-ready executable: `.artifacts/research-parity/corpus-runner-authentic-final-v2/ResearchCorpusRunner.dll`, SHA256 `52c2ee2f926a4b65f0cf4aa233c5d98997e982ba4e64834bb55ce5bf49ecefee`. Exact modules/input pins are in `.artifacts/research-parity/authentic-definition-run-binding-v3/manifest.json` (SHA256 `a9009f0f6e2bf82b4817fe95903082fec3bb4e0b92f12d00fe36d5545231f843`). The corrected quote model is the exact immutable `94ca184a...` assembly; Core/Domain/Contracts/source remain the coherent frozen closure.

Command prepared for the approved trigger contract; **not executed while that decision is pending**:

```powershell
dotnet .artifacts/research-parity/corpus-runner-authentic-final-v2/ResearchCorpusRunner.dll .artifacts/research-parity-v15/session-manifest-v2.json 58491f93005182ed072ad6f43c28e3b06cde4a23b6721859a1c9db50980b9b18 .artifacts/research-parity-v15/current-candidate-model-declaration-v1.json 477c9d63c7f5b56a9e41557a8a364409427628429c8914a88df48193da982587 .artifacts/research-parity-v15/source-signal-creation-model-supplement-v1.json 6ebee1b8750794cf009e75d20e2fa6da862ee6acb7397a642f31efbc4f61b897 .artifacts/research-parity-v15/authentic-futures-v3-supplement-v1.json 3a8618485321fffeb0a8ccdb4c5d30c86ecb8ab9edf1ca2c983c997dc6a2b444 .artifacts/research-parity/corpus-four-session-authentic-v1 '2024-12-04,2025-02-27,2025-01-03,2024-12-18'
```

The existing executable preserves the original ITI-only cadence. If the approved contract adds genuine source milestone triggers, that route must be implemented and qualified before this command can claim the new contract. Do not reuse an existing output directory or overwrite accepted binaries when rebuilding.

Focused binding smoke passed: `.artifacts/research-parity/authentic-definition-binding-smoke-v3/receipt.json`. It loads all nine authentic definitions, binds four strategy targets through the existing Core method, preserves the original definition/Draft state and modeled availability, and checks corrected quote/feed generation agreement. It invokes no strategy workflow, full session, financial host or development process. No fresh-source parity pass is claimed; the trigger decision is the remaining blocker.



## Shared serialized entry successor

The user approved actual ITI plus genuine native price milestones and a shared entry dispatcher. Earlier pending-decision notes above describe preserved historical runs only.

The successor build is `.artifacts/research-parity/corpus-runner-serialized-v1/ResearchCorpusRunner.dll`. It selects the coherent source/Core/Contracts v26 closure, existing Domain and immutable corrected policy. Exact selected-file pins and copied sources are in `.artifacts/research-parity/serialized-runner-binding-v1/receipt.json`. Build succeeded with zero warnings/errors. The direct component remains separate from owned-profile/Q12 qualification.

Focused receipts: `.artifacts/research-parity/shared-dispatch-independent-exit-smoke-v3/receipt.json` proves the actual exit kernel consumes stop row12 while shared entry evaluation is blocked, followed by genuine worker join. `.artifacts/research-parity/serialized-definition-binding-smoke-v1/receipt.json` proves authentic definitions remain bound correctly.

The research replay captures four immutable snapshots, queues them through the same shared dispatcher primitive used by normal ITI/price ingress, and awaits actual completion before the next logical raw row. This deterministic replay barrier preserves next-record fills; it is not a live-feed requirement. Every raw row updates source and independent exits before snapshot capture. Worker-owned per-source completion diagnostics are written before ticket completion, including faults/expiry/cancellation. No discarded fault or silent queue retry is accepted.

Prepared command for a NEW output directory (do not launch a duplicate while a previous research process owns the same corpus):

```powershell
dotnet .artifacts/research-parity/corpus-runner-serialized-v1/ResearchCorpusRunner.dll .artifacts/research-parity-v15/session-manifest-v2.json 58491f93005182ed072ad6f43c28e3b06cde4a23b6721859a1c9db50980b9b18 .artifacts/research-parity-v15/current-candidate-model-declaration-v1.json 477c9d63c7f5b56a9e41557a8a364409427628429c8914a88df48193da982587 .artifacts/research-parity-v15/source-signal-creation-model-supplement-v1.json 6ebee1b8750794cf009e75d20e2fa6da862ee6acb7397a642f31efbc4f61b897 .artifacts/research-parity-v15/authentic-futures-v3-supplement-v1.json 3a8618485321fffeb0a8ccdb4c5d30c86ecb8ab9edf1ca2c983c997dc6a2b444 .artifacts/research-parity/corpus-four-session-serialized-v1 '2024-12-04,2025-02-27,2025-01-03,2024-12-18'
```

This four-session diagnostic must finish and receive independent candidate/trade comparison before any full499 launch. Full499 also needs an explicit bounded storage plan. No legacy parity pass is inferred from healthy workflow completion.

## Final logical-entry-cap and canonical identity successor

The current four-session executable is `.artifacts/research-parity/corpus-runner-serialized-entrycap-v1/ResearchCorpusRunner.dll`. It selects copied v27 source/Core/Domain/Contracts modules and the immutable corrected quote policy. Exact pins, execution-definition hash and copied sources are in `.artifacts/research-parity/serialized-entrycap-runner-binding-v1/receipt.json` (SHA256 `266d6ee2630a109497d884042e34a0362a77d188ff8aafe096538c3edd05c438`). Earlier executables above remain preserved historical artifacts.

The original Morning Bull logical target is an entry-fill cap, not a fixed profit exit. Actual composed instructions must carry it; the next modeled fill must be strictly below it. Missing targets fail the contract, and fills at/beyond the cap are explicit No Fill. The trade retains `LogicalEntryTarget` separately from `BrokerFixedExitTarget`; Morning Bull monitor/fixed target remains null and genuine native exit/stop semantics remain unchanged. Twenty-eight focused execution checks passed; proof `.artifacts/research-parity/legacy-execution-entrycap-proof-v3/receipt.json`.

Final closure smokes: `.artifacts/research-parity/shared-dispatch-independent-exit-smoke-v4/receipt.json` and `.artifacts/research-parity/serialized-entrycap-definition-binding-smoke-v1/receipt.json`. Full source identity uses separately encoded typed components before the shared canonical key, avoiding delimiter ambiguity.

The following exact command was launched once into a new output after the earlier research PID finished:

```powershell
dotnet .artifacts/research-parity/corpus-runner-serialized-entrycap-v1/ResearchCorpusRunner.dll .artifacts/research-parity-v15/session-manifest-v2.json 58491f93005182ed072ad6f43c28e3b06cde4a23b6721859a1c9db50980b9b18 .artifacts/research-parity-v15/current-candidate-model-declaration-v1.json 477c9d63c7f5b56a9e41557a8a364409427628429c8914a88df48193da982587 .artifacts/research-parity-v15/source-signal-creation-model-supplement-v1.json 6ebee1b8750794cf009e75d20e2fa6da862ee6acb7397a642f31efbc4f61b897 .artifacts/research-parity-v15/authentic-futures-v3-supplement-v1.json 3a8618485321fffeb0a8ccdb4c5d30c86ecb8ab9edf1ca2c983c997dc6a2b444 .artifacts/research-parity/corpus-four-session-serialized-entrycap-v1 '2024-12-04,2025-02-27,2025-01-03,2024-12-18'
```

Do not repeat this output path or run a duplicate. For a later reproduction, use a never-used output directory. Current health/results and all actual loaded-module pins reside in that output; independent reference comparison is separate from workflow health. No full499, development or financial-host launch is authorized by this component command.

The final four-session run completed with observed exit0 and its original process absent. All four sessions ended flat; all queues joined with maximum one active entry batch and no rejected, expired or failed batches. Totals: 1,756,402 original rows, 3,141 groups, 12,564 snapshots, 62,820 operator decisions, nine modeled trades, $1,634.50 net and 1,382.56 seconds. All 3,478,904,248 bytes of full workflow traces remain retained.

Observed runtime closure: `.artifacts/research-parity/serialized-entrycap-four-session-closure-v1/receipt.json` (SHA256 `aad27d089dd7a059bc277ed272ea82e26e195167f7d23afc715fc76b1566896f`). Actual process completion: `.artifacts/research-parity/serialized-entrycap-process-completion-v1.json`. Four timeline proofs: `.artifacts/research-parity/serialized-entrycap-timeline-proof-v2/`. These establish component behavior and completeness; the separate independent comparison determines reference parity, and missing original full per-ITI traces still prevent a full legacy-pipeline parity claim. No full499 run was started.

## Full 499-session bounded research execution

The user has authorized full-corpus research verification with development and financial lifecycle tests stopped. The qualified compressed successor is `corpus-runner-compressed-v2`, selected by `.artifacts/research-parity/full499-launch-preparation-v3/launch-config.json` (SHA256 `f58abba399ac5526b0b87635c92df418919e7d07e58350aef95b6c0b3f24094b`). Its eight source/economic modules are byte-identical to the accepted v27 four-session reference; only the runner's lossless storage and storage guards changed. The build passed without warnings/errors. All four original full workflow files round-trip through GZip.Fastest with identical decompressed SHA256; the separate storage receipt is `D:/IFM-Research/codex-runs/storage-qualification-20261221-v1/receipt.json`.

`Run-ResearchCorpus.py` uses one independent process per original day, a bounded 1–8 worker pool, and the same full pinned 499-session manifest/date selector for each process. Each day still has one shared account across its four strategies and its own fresh daily state. The original capital convention permits independent daily calculation; comparisons and account aggregation must restore chronological order. Research concurrency is not permission to overlap events inside a session or start a financial host.

Example fresh full run (execution owner launches once after final preparation review):

```powershell
python tools/backtesting/Run-ResearchCorpus.py --config .artifacts/research-parity/full499-launch-preparation-v3/launch-config.json --output D:/IFM-Research/codex-runs/full499-compressed-v1 --workers 4
```

The controller verifies all qualified runtime/input pins before each child launch and verifies actual loaded module bindings on completion. Processes run without popup windows. Each completed session must be healthy, flat, joined, with zero technical/missing/queue failures, a sealed gzip footer and exact compressed/uncompressed byte-count metadata. Its immutable receipt pins all actual output files. Seven focused controller contract tests passed. The independent reviewer, not this controller, establishes legacy parity.

A `STOP-ADMISSION` file in the run root prevents new children while existing research children drain. This supports an initial four-worker throughput/semantic sample without redoing completed days. Remove that sentinel and invoke the identical command with `--resume` to continue unstarted days. Resume rechecks all completed artifact pins and the exact controller/config/runtime binding. Failed or interrupted attempts are preserved and rejected for automatic retry; a reviewed fresh successor run with an explicit residual-date configuration is required, then coverage is reconciled across immutable runs. This is intentional offline simulation, not live strategy intent recovery or replay.

All workflow records are retained as UTF-8 `workflow.ndjson.gz`; `trace-format.json` declares the format and byte counts. Failed pre-seal output is explicitly marked partial/incomplete. Root output must be a fresh dedicated child of `D:/IFM-Research/codex-runs/`; 50 GiB free space is required before new child admission and at runtime checkpoints. Docker/database directories and existing evidence are never reused or removed. No full-corpus or financial acceptance follows merely from launching the controller.
