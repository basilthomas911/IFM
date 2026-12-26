# Minimal C# in-memory application proof

**Latest qualification:** IM00–IM08 complete (9/9,100%). [Frozen Rust handoff](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im08-rust-handoff-v1/README.md): V8 financial profit repeat110.8950022s, full durable close/retirement verified; approved strategy/replay increment75.88MiB within128MiB, financialhost separately measured/bounded. Development stays stopped; DR1/SB1/V33 and original failures preserved. SP16–SP19/Rust production remain separate.
This candidate implements IM00–IM08 in revision 2.1 of the ES Daily snapshot implementation plan. The current instruction is to finish those milestones before SP16–SP19. It does not authorize starting Development or the separate Rust redesign.

## IM00: frozen composition

Use the four-target snapshot capture and the five existing C# operators. Do not copy their business rules into the runner. The selected Morning Bull policy is V33's locked entry threshold, 0.50-point exponential tightening and minimum distance of 50% of the locked threshold. No strategy calibration is changed here.

| Dependency | Classification | Use |
|---|---|---|
| V33 controlled source, frozen indicators/calibration, prepared configuration, instrument/calendar and independent expected values | Shared immutable context | Load and verify once. Retain actual-size arrays; never query external input providers during replay. |
| `NativeTapeDataContract` | Load/preparation only | Decode the bounded 644 KB supplied DBN fixture using the existing decoder. This is not an archive import or historical rebuild. |
| `EsDailyFactOnlyNativeIntake` / retained factual memory / `EsDailySnapshotCapture` | Fresh case state | Observe current facts and capture each real trigger without strategy eligibility admission. Do not reuse opening snapshots as later observations. |
| `EsDailySerializedSnapshotIngress` and normal four-target selection | Fresh case state | Serialize ITI and price milestone entry evaluation; preserve independent exits. |
| `EsDailySnapshotWorkflow` and existing market/selection/composition/risk policies | Existing C# business implementation | Five linked outcomes and explanations for each snapshot. No alternate strategy calculator. |
| `ReplayTimeProvider` and run-owned identity | Fresh case state | Cursor-safe logical timers; fresh scope, trigger, canonical snapshot/group/evaluation identities. System monotonic time bounds the actual case. |
| Named fault dispatcher, bounded decision/result sink | Fresh case state | NoFault avoids per-record evidence allocation. Fault variants use case-local overlays, never mutate the shared context. |
| Real financial actor family, risk, single actor, paper protection, emulator, PostgreSQL transactions, financial audit and NATS transport | Financial persistence/authority; isolated financial cases only | Reuse existing material-effect recording and ownership checks. Measure necessary I/O and include it in the case deadline. No live broker route or Development configuration. |
| Genuine bounded native `Apply` child and authenticated lifetime | Required existing financial-owner dependency | Retain only if the financial facade still requires it. Supply already-loaded inputs, with no feed/download/archive bootstrap. Measure startup separately and case work within the case deadline. Never fabricate a PID, native acknowledgment or readiness. |
| Committed journal reader/cache | Candidate compatibility seam | Share one reader across native journal owner, protection and paper exit monitor. Publish only genuinely committed events. Cache misses fail closed; there is no silent database fallback during replay. |
| Provider/download bootstrap, full feed host, UI, research corpus, broad transport/control performance experiments | Deferred integration | Not part of this minimum case. Do not import their whole host to obtain one missing service. |

The financial facade's current concrete native-lifetime requirement is an explicit dependency, not evidence that a managed source is already admitted. The normal source actor currently returns an entity acknowledgment rather than a committed row. A truthful post-commit publication is required before the prepared journal cache can qualify. Hooking that boundary changes infrastructure only; normal source, strategy, risk, order and emulator rules remain intact.

## Frozen fixtures and independent oracles

Fixtures live under `D:\IFM\Backtesting\B3-Candidate-Components` and remain unchanged. The original runtime reference package is `D:\IFM\Backtesting\B3-Candidate-Packages\b5-morning-bear-loss-v33\parent`. Any changed infrastructure DLL must be identified as a candidate descendant; it cannot be labelled the unchanged V33 package.

| Case | Fixture | Independent expected financial result |
|---|---|---|
| Morning Bull profit | `morning-bull-exp050-profit-v1/final-case-v1/case.json` | Buy one at 6002.25; sell at 6027.25; gross $1,250; fees $2; net $1,248; final cash $101,248; zero open positions. Normal exponential-threshold exit. |
| Morning Bull loss | `morning-bull-exp050-loss-v1/final-case-v1/case.json` | Buy one at 6002.25; sell at 5992.25; gross −$500; fees $2; net −$502; final cash $99,498; zero open positions. Normal trailing-stop exit. |
| Morning Bull No Trade | Independently supplied valid first continuous RTH observation, complete preparation/market inputs, no Bull DC yet | Normal capture certifies `Wave.NotObserved`; Regime records `NotEligible / RD.WAVE_NOT_YET_OBSERVED`, and the other four operators record their actual explained downstream dispositions. No submission, fill, exposure or account change. |

The profit/loss expected files are the existing `source-fixture-v1/assertions/expected.json` files. Expected values are not generated from actual test output. These are **SyntheticControlled** fixtures, not a new claim of research-corpus parity or live-source provenance. The No Trade recipe is the existing normal/research wave-absence producer contract, not a configuration/preparation error relabelled as No Trade.

## Visibility, timing and limits

Load the bounded source and auxiliary publications once. A case-local cursor determines what has actually arrived: event time alone does not make a later available publication visible. Preserve source ordinal and the existing replay priority ordering. Before advancing the clock, drain work due at the current cut and dispatch earlier logical timers; never skip them or sleep to emulate historical time. Future loaded values must not affect an earlier snapshot. Every new case has fresh mutable state, callback generation and identities.

Prepared context ≤64 MiB; wave arrays ≤8 MiB; case evidence ≤16 MiB; incremental strategy/replay memory ≤128 MiB above measured pre-case idle, with the existing financial host measured and bounded separately per the explicit IM08 user amendment. These are ceilings, not reserved buffers. The physical ≤120-second case deadline begins at command acceptance and includes load, fresh state, replay, required financial acknowledgments/readback and cleanup. One-time preparation and a declared reusable private host startup are measured separately. Report cold/prepared/warm results honestly; intent-only evaluation is not a financial lifecycle.

## Execution authority and acceptance

The user's request to complete all nine milestones authorizes their necessary candidate implementation and isolated test work. Financial tests are limited to disposable run-owned paper/emulator resources after the actual readiness and isolation checks pass. Development, live brokers/accounts and frozen DR1/SB1 are excluded. Do not run post-handoff fault campaigns without the existing supported recovery path. Preserve uncertainty and retained financial state on a failed/ambiguous handoff; never replay strategy intent to repair it.

Each milestone is accepted only with its actual result evidence. Existing V33 successes are reused fixtures/evidence, not new IM04/IM05 or 120-second passes. IM00 freezes this composition and its explicit compatibility work; later milestone acceptance must demonstrate the implementation. SP16–SP19 remain separate acceptance gates after IM08. Future Rust production implementation belongs to the user's roadmap.
