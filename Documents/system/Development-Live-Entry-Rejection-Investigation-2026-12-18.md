# Live entry rejection investigation — December 18, 2026

Read-only audit of the normal development application. All displayed times below are Eastern (UTC−05:00). No application code/configuration, financial data, running services or lifecycle tests were changed.

## Confirmed conclusion

One Afternoon Bull Fade market setup reached the resident entry decision owner at 14:51:51.924519. Its strategy-pattern and pressure conditions allowed a candidate, but current-indicator validation blocked it before an authorized opening workflow/order proposal was created. This is a live timestamp/data-admission problem, not evidence that Risk Management rejected an otherwise approved order. Composition and Risk Management never ran for the inspected afternoon workflow rows.

There is no demonstrated valid Afternoon Bear setup rejected by risk: the owning source snapshot contains zero Bear entry candidates. Intermittent source admission failures prevent claiming that every potential Bear opportunity was evaluated on healthy inputs.

## Exact Bull original input

The committed session event is 16271296; decision fcb492d3-3ab7-06e6-41ed-361b39416fa1. Its native input is epoch af1094bc-4215-050b-7b8f-84267ee787ec, ordinal 107261; original journal input 6126869, command d359f5de-9d0c-0636-f4f3-eacc0ab8bffb. The original input was exported and decoded without running the application or replay.

| Field | Actual |
|---|---|
| Signal | 14:51:51.924519 |
| Expected completed five-minute cohort | 14:50:00 |
| Frozen ES/Daily EMA cohort | 14:35:00 |
| Frozen cohort recorded calculation/publication metadata | 14:35:00.034322 |
| Frozen cohort age at signal | 16 minutes 51.924519 seconds |
| Frozen ES/Daily ATR | 6.262045780055575 |
| Separately captured current Daily ITI ATR | 5.922272076815633, from the 14:50 cohort |
| Original MorningObservation reason | MORNING.COMPLETED_EMA_NOT_CAUSAL |
| Final resident decision | ES_DAILY.ENTRY_SOURCE_NOT_LIVE |

The decision committed approximately 2.123 seconds after the signal. Its batch had EntryAllowed=true, IndicatorsUnavailable=false and SourceInputsIncomplete=false. These facts rule out attributing this decision simply to an over-15-second queue lag or an unarmed financial actor.

## Why fresh indicators were not selected

The persisted EMA and ATR projections agree on the newer source sequences, observation IDs and timestamps. Newer cohorts existed, but their recorded calculation times preceded their own bar end:

| Cohort end | Recorded calculation time | Difference |
|---|---|---:|
| 14:40:00 | 14:39:59.949751 | −50.249 ms |
| 14:45:00 | 14:44:59.909422 | −90.578 ms |
| 14:50:00 | 14:49:59.929816 | −70.184 ms |

`EsDailyCausalInputCapture.Capture` requires both EMA and ATR CalculatedAtUtc >= the inferred five-minute bar end before replacing its cached common cohort. These three cohorts fail that exact check. The input proves the capture retained the 14:35 pair, rather than attaching the current 14:50 pair. This is not a missing EMA/ATR calculation or a 17-minute-old market trade.

The producer/consumer timestamp contract is inconsistent: `FuturesTradeSessionBarAccumulator.Apply` closes a bar when a trade's exchange event timestamp crosses the interval end; `ObservationBucket.Close` stamps CalculatedAtUtc from the local TimeProvider. Those clock domains can differ by tens of milliseconds. ATR copies the bar's calculation timestamp, and the capture treats a pre-end local timestamp as disqualifying. The data establish the inconsistent timestamps; this audit does not independently measure NTP offset at each historical boundary.

`EsDailyIndicatorCohort.IsCurrent` then correctly recognizes the retained 14:35 cohort as outdated for a 14:51 observation. `EsDailySessionCalculation.Observe` locally disables entry and writes ENTRY_INDICATOR_COHORT_UNAVAILABLE, then overwrites that with the less specific ENTRY_SOURCE_NOT_LIVE. This hides the precise failed gate from the final decision reason.

## Strategy gates versus infrastructure gates

The Bull candidate itself demonstrates the required RTH directional change, strong EMA-at-DC condition, first extension and entry window were met. The directional change was at 13:00:00.794554, price 7358.50; the extension at 14:51:51 was 7368.75 against a 10-point threshold. The published Bull window was 13:30–15:00.

Pressure and history were qualified. Activity was 0.9111402573981474; the exact FailureConditionedPressure implementation returns Keep=true/ BaselineBelowRelativeActivity when activity < 1. No capacity decision existed. The current-indicator check is the identified rejection, not the pressure filter, capital rule, contract mismatch or financial actor refusal.

This establishes an otherwise eligible market-pattern candidate, not a guarantee that a completed order proposal would pass every later composition/risk/broker check: those stages were never exercised for this candidate.

The first extension is marked consumed before final current-cohort admission. Once this observation is rejected, a later healthy tick does not retry this same wave's first extension. That is the existing no-late-entry behavior; no replay or hypothetical submission was performed to override it.

## Workflow and actor evidence

The ordinary Generate-completion bridge deliberately publishes analysis-only updates while the resident ES/Daily owner controls entries. It prevents duplicate automatic execution. The 198 workflow rows started in the 13:30–15:45 windows all stopped with TS.WORKFLOW.ANALYSIS_ONLY. They are not 198 rejected financial proposals or 198 full afternoon setup validations.

The broader noon–15:44:23 snapshot contains 306 No Trade analysis workflows. Primary reasons: 299 analysis-only, two unknown volatility, three stale VX, one baseline-text Market Condition stop that also includes stale VX, and one Monthly condition failure with Dislocated/Poor liquidity/Elevated stress/Shock volatility. All 302 rows reaching selection failed the execution-permission rule; Order Composition and Risk Management had zero invocations. See the row-level audit below.

The March actor armed at 12:09:59 and was accepting submissions. Its 19,448 committed financial source events through 15:45:49 contain zero proposals, holds, reservations, acceptances or refusals. Broker commit 236, cash $995,927.20 and zero positions were unchanged. There is no evidence of a downstream financial gate blocking this Bull submission.

Morning Bull and Bear entry windows end at 11:00; March automatic authority was restored around 12:10. Today's morning non-execution therefore cannot establish that those strategies reject valid live setups.

## What earlier successful backtests prove

The retained eight-case work tested synthetic controlled price paths with prepared history, freshly authored trading state and explicit financial configuration. `Build-ControlledEsDailyFixtures.py` authors the exact reversal/extension/exit paths; `Prepare-AfternoonQualification.py` labels them SyntheticControlled. The driver verifies complete opens/closes and financial durability through the single actor.

Those results demonstrate that each strategy can complete the exercised lifecycle with qualifying inputs. They do not prove every live service/configuration/indicator-timing path is equivalent. Replay uses an explicit logical frame clock and causal barriers; the live system combines exchange event timestamps with physical host calculation timestamps. The live mismatch identified here was not established as covered by those successful happy cases. No claim is made that all earlier passes used today's exact application binaries.

The approved parity design explicitly records restricted replay scope, omitted workflow preparation and incomplete application/UI parity. It states that the earlier eight financial lifecycle passes do not certify full application parity. Presenting those passes as proof of complete live readiness would overstate their coverage.

## Recommended scope after review

Correct and qualify the shared bar/indicator timestamp contract and common-cohort selection; retain genuine completed-bar, source-provenance, financial and risk checks. Preserve the exact original timestamps rather than silently replacing historical facts or admitting stale indicators. Make the final rejection retain its precise failing gate. Qualification should reproduce exchange/local clock skew, asynchronous EMA/ATR publication, stale fallback, and one-shot extension consumption through the same development entry route. The existing lifecycle evidence does not substitute for these live-admission checks.

This audit provides no evidence that reducing the strategy's economic filters is the necessary fix. It does identify a concrete technical admission defect capable of suppressing a strategy-qualified live candidate.

## Evidence

- [Exact original-input proof](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/bull-exact-rejection-proof.json), with hashes of original payload and projection exports.
- [Original decoded input](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/bull-original-input-structural.json).
- [Newer indicator projections](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/bull-cohort-indicator-projections.tsv).
- [All afternoon cohort timestamps](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/afternoon-indicator-timestamps.tsv).
- [Workflow report](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/workflow/report.md) and [every workflow row](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/workflow/workflow-row-evidence.csv).
- [Single-actor and broker audit](../../.artifacts/dev-restore/afternoon-trading-audit-20261218/single-actor/Handoff.md).
- [Owning session/window evidence](../../.artifacts/dev-restore/es-rollover-20261218-v1/afternoon-inspection-v2/afternoon-audit-summary.json); its earlier undecoded-cohort limitation is resolved by this investigation's original-input export.
- [Parity design and earlier evidence limits](Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md).
