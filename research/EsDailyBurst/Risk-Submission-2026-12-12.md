# Risk authorization → broker submission measurements — 12 December 2026

Release/.NET 11 isolated published ES/Daily actor/emulator round trips. All four strategies, plus the late-afternoon bearish window. No Development restart, backtesting controller, paid data or live orders. Synthetic reference/financial prerequisites remain labelled; no risk rule or durability check was bypassed.

The start boundary is the real portfolio order-composition/risk API reply after its financial outcome has committed. The second boundary is the durable workflow projector observing that authorization and initiating execution handoff. The submission boundary is entry into `ITradeBroker.PlaceAsync`. The endpoint is completion of the emulator opening order’s durable ledger save. **None of these endpoints is a fill.**

## Low-overhead boundary confirmation

Only the three named boundary activities are sampled; actor/SQL tracing and meters are disabled. Values are elapsed wall time, not calculation CPU time. Five controlled cases are not production latency percentiles.

| Case | Risk API call | Authorization reply → broker call | Broker call → durable acceptance | Authorization reply → durable acceptance |
| --- | ---: | ---: | ---: | ---: |
| AfternoonBearExtension-Target-False | 108.33 ms | 1,089.68 ms | 2.94 ms | 1,092.62 ms |
| AfternoonBearExtension-Target-True | 124.76 ms | 1,290.39 ms | 3.43 ms | 1,293.82 ms |
| AfternoonBullFade-Target-False | 143.31 ms | 1,147.66 ms | 3.22 ms | 1,150.88 ms |
| MorningBear-Target-False | 108.63 ms | 1,204.19 ms | 3.85 ms | 1,208.04 ms |
| MorningBull-Target-False | 240.05 ms | 2,131.35 ms | 86.62 ms | 2,217.97 ms |

## Fully traced path

Chronological transition rows sum to authorization reply → durable emulator acceptance. Each includes its actor work, persistence, transport and waits until the next named boundary; the rows are not pure computation or pure mailbox overhead.

| Phase | AfternoonBearExtension-Target-False | AfternoonBearExtension-Target-True | AfternoonBullFade-Target-False | MorningBear-Target-False | MorningBull-Target-False |
| --- | ---: | ---: | ---: | ---: | ---: |
| Authorization reply -> committed workflow dispatch | 275.23 ms | 446.14 ms | 293.25 ms | 294.55 ms | 695.59 ms |
| Committed workflow -> execution handoff starts | 2.37 ms | 3.50 ms | 2.23 ms | 3.23 ms | 13.90 ms |
| Execution handoff admission/transitions | 204.71 ms | 364.11 ms | 223.82 ms | 229.85 ms | 333.17 ms |
| Register fund order | 87.65 ms | 100.36 ms | 86.84 ms | 106.97 ms | 235.36 ms |
| Create trade order + handoff | 144.99 ms | 133.90 ms | 140.92 ms | 133.70 ms | 279.82 ms |
| Approve trade order + handoff | 109.12 ms | 127.41 ms | 143.86 ms | 143.43 ms | 134.85 ms |
| Ready trade order + handoff | 135.28 ms | 129.87 ms | 111.73 ms | 115.20 ms | 141.40 ms |
| Bind execution + handoff | 121.82 ms | 136.43 ms | 131.48 ms | 115.24 ms | 172.95 ms |
| Record/start order execution + handoff | 54.32 ms | 62.96 ms | 54.75 ms | 52.88 ms | 95.59 ms |
| Create broker order + dispatch | 63.54 ms | 72.27 ms | 75.01 ms | 60.33 ms | 263.48 ms |
| Broker adapter call -> durable emulator acceptance | 3.03 ms | 3.71 ms | 3.35 ms | 3.22 ms | 87.23 ms |
| **Total** | **1,202.06 ms** | **1,580.65 ms** | **1,267.24 ms** | **1,258.60 ms** | **2,453.34 ms** |

## Overlapping supporting evidence

| Case | Actor-processing spans / distinct actors | Npgsql spans | DB-provider interval union | Commit count / interval union |
| --- | ---: | ---: | ---: | ---: |
| AfternoonBearExtension-Target-False | 17 / 7 | 250 | 854.32 ms | 32 / 167.41 ms |
| AfternoonBearExtension-Target-True | 17 / 7 | 250 | 1,090.02 ms | 32 / 155.15 ms |
| AfternoonBullFade-Target-False | 17 / 7 | 250 | 892.99 ms | 32 / 153.97 ms |
| MorningBear-Target-False | 17 / 7 | 250 | 893.49 ms | 32 / 161.18 ms |
| MorningBull-Target-False | 17 / 7 | 259 | 981.86 ms | 32 / 159.08 ms |

Provider spans include client SQL, connection/pool operations and explicit transaction-commit waits. Nested intervals are merged before calculating union time. DB and actor elapsed intervals overlap the chronological phase budget and must not be added to it. They do not isolate SQL-server CPU or network time.

The existing mailbox wait meter has actor type but lacks per-command identity and is recorded before the processing activity starts. Global mailbox meter sums would include unrelated work. Consequently this report shows **correlated handoff/transition elapsed time**, and explicitly leaves pure per-command mailbox queue time unquantified. No residual is assigned wholesale to GC, actors or SQL.

## Evidence

Raw boundary timings, all full OTEL spans, transaction IDs, redacted SQL fingerprints, actor timelines and metrics are retained under `.test-results/es-risk-submission-latency-20261212`. `analysis.json` contains every case and the additive-boundary checks. `risk-submission-traced.trx` and `risk-submission-boundaries.trx` verify genuine automatic opening, full closing, financial reconciliation and ownership handoff. The test’s manual fixture preparation lookup is deferred until after automatic opening-order acceptance so it cannot create the measured order or race that path.

Telemetry changes add only the risk API, committed-authorization dispatch and emulator adapter call spans, plus an opt-in boundary-only test listener. No production ordering, authorization, durability or trading rules were changed.

## Reproduce

Build `TomasAI.IFM.Domain.Trade.IntegratedTests` in Release using the existing artifact directory. Run the existing round-trip theory with `FullyQualifiedName~EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract&DisplayName~Target`.

For full tracing set `IFM_ES_DAILY_LATENCY_OUTPUT` to the absolute `traced` directory, `IFM_ES_DAILY_LATENCY_TRACE=1`, and `IFM_ES_DAILY_LATENCY_DEFER_FIXTURE=1`. For the confirmation use the `boundaries` directory, `IFM_ES_DAILY_LATENCY_TRACE=0`, `IFM_ES_DAILY_LATENCY_BOUNDARIES=1`, and keep `IFM_ES_DAILY_LATENCY_DEFER_FIXTURE=1`. Run these passes sequentially, with no compiler or competing benchmark in their measured intervals. Use the TRX filenames listed above. Run the broker regression filter `FullyQualifiedName~BrokerCapabilityTests|FullyQualifiedName~ManualOrderEmulatorTests|FullyQualifiedName~DevelopmentEmulatorQuoteSafetyTests` with TRX filename `broker-regression.trx`.

Then run `research/EsDailyBurst/risk_submission.py` with the installed research Python interpreter from the repository root. It verifies chronology, accepted broker outcome, phase sum equality, expected strategy/window labels and successful TRX counters before reporting complete.
