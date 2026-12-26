# Portable C# proof contract — frozen IM08 reference

IM00–IM08 are accepted (9/9,100%). The versioned [frozen handoff bundle](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im08-rust-handoff-v1/README.md) and its SHA-256 manifest are authoritative; this file remains a concise navigation reference. Financial profit/loss, explained No Trade, the focused failure campaign and the fresh V8 profit repeat passed. The approved128MiB scope covers strategy/replay; financial-host footprints and existing guards are reported separately. This is a fixture/observable-behavior reference, not a Rust engine design or production certification. The user's Rust roadmap owns implementation architecture.

## Inputs and provenance

Use the existing SP02 case/snapshot contracts and their canonical encoding. A prepared input manifest pins the original case, complete future tape, DBN, calibration and explicit auxiliary publications. Keep original V33 profit/loss expectations independent of actual output. `PreparedContext<TSnapshot>`, `WaveObservation` and `PreparedPublicationDataset` are the current C# loader/view contracts; port their external meaning, not CLR object layouts.

Every input retains its classification. The selected Morning Bull cases and supplied healthy market publications are **SyntheticControlled**. Native source acknowledgments authenticate actual native processing, but do not turn synthetic calendar/indicator/publication inputs into live observations. The 499-session research qualification is separate evidence with its own comparable/excluded-day scope.

Validate pinned bytes and structural bounds once at load. Replay consumes typed immutable memory through a fresh causal cursor. Reusing context must not reuse mutable trading state, identities, callback generations, timers, faults or financial authority. Do not reconstruct a missing publication or inject expected fills/PnL to make a test pass.

## Time, numbers and order

Preserve exact signed nanoseconds, ordinals, source hashes and canonical tagged-number representations; never round them through binary floating-point JSON or JavaScript numbers. Preserve the existing .NET-tick ceiling conversion where required by a reused financial API, while retaining original nanoseconds in source evidence. Prices use the contract's exact tick/decimal rules; for these ES fixtures one tick is 0.25 points and one point per contract is $50. Money/cost assertions use exact declared fixture amounts and rounding, not an unbounded tolerance.

The normal replay coordinator's availability, priority, source-order and timer contracts remain authoritative. Loaded future data stays invisible until its availability cut. Drain due logical work before advancing virtual time. Event time alone does not establish visibility. Preserve ties and original source coordinates; do not invent ITIs at price crossings. ITI and price-milestone entry triggers use the shared serialized ingress; independent exits retain their normal owner.

Each trigger gets immutable target snapshots without an eligibility admission check during capture. Each target records all five normal operator outcomes and explanations. Preparation errors, missing data, technical faults and cancellation remain distinct from a genuine explained business No Trade. Risk approval alone is not proof of submission, fill or close. Strategy evaluation remains best effort realtime with no restart/replay of missed strategy intent; offline controlled replay does not change that production contract.

## Fault script and results

The wire script version is `IFM.InMemoryFaultScript.v1`, bounded to 64 KiB, 64 instructions and the existing closed selector/action enums in `IMPreparedContext/FaultScript.cs`. Preserve point, before/after timing, genuine source ordinal, target, operator and occurrence. Copy-on-write missing-input variants never mutate shared context. A fault being requested, reached, fired and having an observed outcome are separate facts.

Results separate execution outcome from test verdict, as in `CampaignCaseResult`. Preserve original causes, actual five-operator records, duplicate suppression and material effects. A Rust error/panic may have a different language-specific name but must map to the same category, stage and observed side effects. NoFault must remain passive. Current campaign scope ends before material financial handoff; broker loss, partial fills and post-handoff recovery remain explicitly unqualified by that campaign.

## Three baseline oracles

| Case | Expected financial behavior |
|---|---|
| Morning Bull profit | Buy one at 6002.25, sell at 6027.25; gross $1,250, fees $2, net $1,248, final cash $101,248, flat. Selected locked-threshold/exponential stop policy unchanged. |
| Morning Bull loss | Buy one at 6002.25, sell at 5992.25; gross −$500, fees $2, net −$502, final cash $99,498, flat. Normal initial trailing stop. |
| Morning Bull No Trade | Valid causal observations with no Bull DC yet; normal `RD.WAVE_NOT_YET_OBSERVED`, linked downstream decisions, no submission/fill/exposure or account change. |

Financial qualification uses the real C# risk, single actor, paper protection and emulator. Actual current authority and genuinely committed financial events remain authoritative. A successful intent-only result does not satisfy either financial oracle. Keep financial-source component persistence I/O distinct from strategy-input lookup; see `FinancialPersistence.md`.

## Measurement and acceptance bundle

Freeze exact input, policy, source, package/configuration and schema hashes with each accepted result. Keep snapshot/operator/fault evidence, actual order/fill/close references, expected-versus-observed amounts, flatness/durable financial readback and cleanup outcome. A failed or physically quiesced run remains failed; operator process shutdown is not managed disposal, financial reconciliation or controller retirement.

Record cold host startup, load, fresh-state setup, source/workflow execution, financial I/O, verification and cleanup without adding overlapping spans. The physical case ceiling is 120 seconds. Declare measurement coverage for every process, idle/peak incremental memory, allocations, retained bytes and actual sample count. Worker-only peak memory does not prove an aggregate-process ceiling. Two examples do not establish a latency distribution.

The frozen bundle now contains actual profit/loss/No Trade, focused fault, fresh-state repeat and scoped memory qualification receipts. Preserve DR1/SB1, V33 and research originals. SP16–SP19 retain their separate normal-feed/UI/performance/compatibility gates; no Development rollout or Rust implementation is authorized by this document.
