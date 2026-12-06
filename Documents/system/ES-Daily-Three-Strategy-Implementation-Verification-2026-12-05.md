# ES/Daily three-strategy implementation verification

Verification date: December 5, 2026. **P0–P9 are implemented and locally qualified; the final evidence collector passes.** This report must not be read as an activation of a development or live strategy assignment.

The implementation follows the three-family contract in [the implementation plan](ES-Daily-Three-Strategy-Actor-Implementation-Plan-v0.1.md). It adds the original asymmetric detector as a separately versioned calculation, preserving the existing symmetric calculation and historical policy identities. Business decisions and recovery state belong to command actors and committed events; backend projections and Rust presentation expose that evidence.

## Implemented strategies

| ES/Daily policy | Entry and direction | Exit |
|---|---|---|
| Morning bullish guarded continuation | Strongly bullish EMA stack frozen at an upward DC; 09:30â€“11:00 Eastern; six-completed-month guard selects 15% or 25% of `max(5-minute ATR14, 10)` | Native extension, full-threshold trailing stop from the actual fill, or session flatten |
| Early-afternoon bullish-wave extension fade | Short the first upward extension of the qualifying bullish wave during 13:30â€“15:00 | Frozen DC/extension midpoint, full-threshold trail, or session flatten |
| Afternoon bearish extension continuation | Short the first downward extension of the qualifying bearish wave during 13:30â€“15:00 or 15:00â€“15:45; fixed 15-point detector | Actual fill minus 7.5 points, 15-point trail, or session flatten |

The H2 failure-conditioned filter uses only qualifying resolved history from prior sessions and causal path/price-volume context. The obsolete morning logistic model is not a fallback. New assignment ownership prevents the legacy automatic route from starting a competing workflow. Parameters enforce ES, Daily, emulator scope and one-contract capacity.

## Startup, shutdown and recovery corrections

Business native-input consumption waits for persisted StartApplication activation after actor/bootstrap readiness. Shutdown stops external intake while retaining request consumers and actors until accepted work drains, avoiding dependent-command deadlock. Regression tests cover readiness, cancellation, activation and ordered shutdown.

Durable native intake publishes initialized state only after replay/checkpoint restoration succeeds. Failed checkpoint publication causes the next attempt to replay the durable append. Retries retain original source identities, numeric indicator receipts and bounded in-memory receipt history.

A missing original indicator cohort prevents new entries and keeps a visible degraded health reason. Valid raw price frames still advance the position protection watermark and can automatically close exposure. Accepted positions retain their frozen strategy and exits through actor restart.

Financial closure now verifies the committed closing command UUID and original opening evidence, then releases the accepted position-capacity vector in the same financial transaction as the closing journal. Duplicate delivery cannot release twice; late opening fee updates cannot reopen usage. Historical journals are preserved. Appended MessagePack fields retain old payload readability and default-value semantic hashes.

## Verification evidence

Completed regression suites: 6,002 passing tests across ten backend unit projects, 22 passing typed-parameter storage integration tests, and 455 passing Rust tests across 101 suites. Twenty-two existing C# fixture/opt-in cases and 91 Rust cases remain skipped/ignored; these are not passes. The final isolated integration build has zero warnings/errors; existing Rust compiler warnings remain visible in its log.

The machine-readable evidence collector is `scripts/Verification/Collect-EsDailyThreeStrategyQualification.py`. Its final report is written only after every required distinct full-host case is represented by passing evidence. Earlier failed/aborted runs are retained; focused reruns are not added to full-suite totals.

Historical compatibility passes across 756 partitions and 289,758,979 price observations, matching 530 bar trades and 355 raw-tick trades, including monthly and annual aggregates, with zero mismatches. This executes current C# actor calculations and monitoring in an offline replay. It does not represent 290 million emulator order executions. Archived compatibility costs are separate from actual emulator fills and commissions.

Full-host tests use isolated PostgreSQL, NATS, actors, projections, funded workflows, emulator orders/fills and financial accounting. External provider subscription realization and executable bid/ask quotes are explicit test adapters. Successful closures require a flat broker/position, reconciled ledger/emulator cash and P&L, zero held/working/position capacity and reserves, and unchanged orders/journals/cash on source retry.

The on-demand runner is `scripts/Verification/Verify-EsDailyThreeStrategies.ps1`. Its constituent checks passed individually; the script has not been run as one uninterrupted job. No automatic CI triggers, paid data, live orders or development strategy assignments are enabled by this work.

## Final full-host result and provenance

There are **35 distinct passing required full-host cases**: 25 strategy cases (22 automatic round trips and three deliberate H2 rejections), four startup/indicator/source prerequisites, one six-month history test and five deployment lost-reply/resume boundaries. Normal lifecycles cover target, stop and no-tick cutoff for all three strategies, including both bearish windows. Additional cases cover active filters, 15%/25% morning choices, downside fallback, original-input loss, shortened sessions, actor restart and automatic day/month activation.

The exact collector inputs are six unchanged passing cases from `es-daily-final-full-host-32.trx`, ten completed passing cases from the deliberately aborted `es-daily-final-full-host-36.trx`, eighteen passing cases from `es-daily-protection-rollover-final-37.trx`, and the corrected single-case `es-daily-entry15-final-38.trx`. The 19-case run37 was **18 passed / 1 failed**; its 15% fixture moved the controlled clock before opening finished. The final fixture holds time at entry until the real workflow fills, and run38 passes. Earlier failures remain recorded and are not counted as passes. Focused checks overlap full suites and are not added to totals.

The required final set is enforced by exact test names in `.test-results/es-daily-three-strategy-implementation/final-qualification.json`, including per-strategy coverage. The implementation plan and `qualification-status.json` point to this final evidence while retaining intermediate failures. No shared-development strategy was activated; the development API continued running unchanged.
