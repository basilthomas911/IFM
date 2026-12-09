# Research and Application Backtesting — Implementation Plan

**Version:** 0.1  
**Date:** 2026-12-08  
**Status:** Proposed; documentation only. No implementation or acceptance claimed.

## 1. Accepted scope and relationship to existing work

Provide two clearly named workspaces in the Backtesting UI:

- **Application Backtest:** one selectable trading day, using the complete isolated application, its normal actors, persistence, historical market-data provider and broker emulator. Its purpose is end-to-end validation under recorded trading-day conditions. The primary result is a grid of positions actually executed by the application, supported by readiness, workflow, financial and shutdown evidence.
- **Research Backtest:** a selectable date range, using an in-process strategy simulation with the shared C# calculations first. Reuse the current Backtesting UI's date-range controls, charts and Results components as the basis of this workspace. It has an ES price/ITI chart with position markers, a P&L/equity chart, and expanded performance metrics beneath them. A Rust calculation engine is a later, measured option behind the same contract.

Initial strategies remain the three currently versioned ES/Daily strategies and their failure-conditioned selection rules. This plan does not retune them, migrate .NET, acquire market data or authorize live orders.

The [Application implementation plan](Application-Backtesting-System-Implementation-Plan-v0.1.md), [design](Application-Backtesting-System-Draft-Design-v0.1.md), [specification](Application-Backtesting-System-Specification-v0.1.md) and [execution profile](Backtesting-Execution-Profile-v0.1.md) continue to govern full-application mechanics. This plan changes their public UI arrangement: retain the current date-range workspace for Research, give Application a day selector and validation-oriented views, and retain deep financial/performance views in Research. Do not restart completed foundations or mark unfinished Application P0–P9 gates complete because Research is delivered.

Implementation phases below are **B0–B9**, distinct from existing Application **P0–P9**.

## 2. Verified starting points and limits

- `research/EsDailyParity.Runner` already calls shared `EsDailySessionCalculation.Observe`, the original asymmetric ES/Daily detector and `EsDailyMonitoring.Start/Observe`. Those calculation methods are also used by the application command/position paths.
- Its saved compatibility report records 756 partitions and 289,758,979 observations, with no differences from its frozen research reference: 530 bar-based trades and 355 tick-based trades. This is earlier offline compatibility evidence, not a benchmark of the current source and not proof of application emulator fills.
- The existing harness has research-output paths, an external research DLL reference, compatibility bootstrap assumptions, saved historical context and hard-coded execution costs. It is a starting point, not the finished Research product.
- The current Rust eGui Backtesting workspace already has date-range admission, Charts and run views, and a Results tree/detail view. Its network, run-generation and committed financial provenance assumptions currently target Application. Reuse presentation components; do not simply relabel the current API connection as Research.
- Full-application minute measurements were 62.7287464 seconds in v43 and 48.912297 seconds in v44 for the same quiet evening minute: 149 market trades, 2,040 book records and 240 timers. The result does not establish market-open or full-day speed. v44 full-day Application acceptance remains pending.

## 3. UI ownership and behavior

### 3.1 Common shell

Use top-level **Research Backtest** and **Application Backtest** selections. Display mode, run identity, engine/version, input resolution and status on every result. Keep editable next-run settings separate from the frozen active-run configuration. Changing a tab never starts or stops a run, changes strategy parameters, resets data, or redirects an existing run to another engine.

Retain only the existing two public VS Code launch choices: Development and Backtesting. Do not add a third public launch script for Research. The Backtesting launcher opens the mode-selecting shell; Research starts only its lightweight runner, while Application explicitly starts/adopts its qualified full-stack control path. Internal helpers may differ. Preserve existing Application/Development exclusive ownership and verified shutdown rules; any broader concurrency change is outside this first release. Research CLI jobs use unique owned output directories and cannot address application stores or broker endpoints.

### 3.2 Application Backtest — selectable day and executed-position grid

Controls: trading-day selector, available local source, frozen ES/Daily parameter bundle, capital/execution profile, Start and Stop. Show the selected CME trading day and its Eastern/local and UTC boundaries explicitly. Private indicator/filter warmup and preceding overnight business-state preparation are separate from the displayed day's executions. Do not shorten the genuine session to obtain a passing result.

The **positions grid is the main view**, with one row per established position and live updates as accepted fills open, partially close and fully close it. Actual executions define timestamps and prices; neither a signal nor order submission counts as a fill.

Default columns, with sensible horizontal scrolling and a column picker:

| Column | Definition / validation purpose |
| --- | --- |
| Position / trade | Stable identity; opens the detail view |
| Strategy | Exact policy name/version; distinguishes morning and afternoon paths |
| Contract | Actual expiry, not merely ES; detects rollover/metadata errors |
| Side / quantity | Long/short; executed opening quantity and remaining open quantity |
| Status | Open, partially closed or closed; missing executions remain visible |
| Entry time / price | First opening-fill time and opening fill-weighted price |
| Exit time / price | Final closing-fill time and closing fill-weighted price; explicit partial/open values |
| EMA at DC | Frozen DC-time stack/state used by the strategy, not today's/latest state |
| ATR at DC | Frozen indicator value at DC; actual locked threshold is a separate field |
| EMA / ATR at entry | Latest qualified completed-bar context available at the first opening fill; unavailable if evidence was not captured |
| Gross / fees / net | Accepted-fill accounting with commissions once; net is not gross minus slippage a second time |
| Outcome | Win/loss/breakeven from fully closed net P&L; open positions have no final outcome |
| Exit reason | Stop, target/extension, scheduled flatten, protection exit or manual Stop disposition, from committed evidence |
| Verification | Reconciled, pending or issue, with the exact reason rather than a blanket green badge |

Column labels must distinguish **DC** and **entry** context. No current indicator lookup may overwrite a frozen decision fact. Show timestamp, bar end, availability and evidence identity in details; absent evidence is unavailable, never reconstructed as if originally observed.

The selected-row detail view provides:

- DC, signal, submit, acknowledgement and individual fill times; signal-to-first-fill delay.
- Locked threshold, entry fraction/distance from DC, initial approved stop distance, actual fill-anchored stop, target and stop/target changes where recorded.
- Exact strategy/parameter-set references, detector policy, source resolution and session/source identities.
- Multiplier, opening/closing fill quantities, prices, commissions, realized P&L and remaining marked exposure.
- Links to original workflow, orders, accepted fills, position events and ledger/reconciliation evidence. Use existing paginated query/detail conventions; missing coverage is explicit.

Partial fills must not disappear into an average: retain individual fills below the row, distinguish first/last opening times, and expose realized-to-date P&L separately from final whole-position outcome. If the current detail contract lacks indicator, exit-reason or journal coverage, extend its owning read projection/API with provenance rather than filling the UI from unrelated caches.

Keep the summary small: opened positions, fully closed positions, open quantity, gross P&L, fees, net P&L and reconciliation state. A separate validation panel shows bootstrap/indicator/feed readiness, workflow failures/rejections, pending handoffs/outboxes/projections, financial agreement, subscription release, and final shutdown/flatness. Preserve valid NoTrade and legitimate rejected-order explanations; errors must not be hidden to obtain a clean result. Sharpe, optimization grids and annual analytics are not Application's main view.

### 3.3 Research Backtest — current workspace adapted for fast runs

Controls: inclusive date range, qualified local source/resolution, strategy bundle, sizing/capital, execution/cost model, engine (C# initially), Start and Stop. No default can silently substitute bars for ticks, drop unqualified days, or mix training with scored results.

Main layout:

1. ES price/ITI chart with DC/extension and position entry/exit markers, with day zoom and exact trade selection.
2. Realized and marked P&L/equity lines over the range, plus drawdown. Price and currency have separate labeled axes/panels, not a shared numeric scale.
3. A multiline metrics section directly below: closed trades; wins/losses/breakevens; win rate; gross/net; fees/slippage model; average winner/loser; expectancy; profit factor; closed and marked drawdown; exposure/holding time; daily Sharpe/Sortino; annualized return where defined; capital return and separately defined margin return.
4. Retain the year/month/day Results tree and trade detail view as a secondary tab. Provide annual, monthly, combined and per-strategy breakdowns and CSV/JSON exports.

Label metric basis, coverage and partial-run status. A one-second visual sample is not tick-exact drawdown. Compute drawdown from the underlying ordered observations even when display points are reduced. Include all eligible no-trade days in daily-return statistics. Insufficient data, zero denominators or unknown historical margin produces an explicit unavailable/estimated qualification, not an invented number.

Both workspaces use one-second **physical-time** presentation updates, not a snapshot per simulated second. Replay never waits for rendering. Coalesce display updates in a bounded latest-snapshot mailbox; never drop strategy inputs, trades or final result persistence. Charts retain extrema/position markers when reducing display points, with exact detail on selection.

## 4. Fast C# Research engine

Build a supported in-process C# runner referencing the owning Domain.Trade and MarketData.Analytics projects. Do not copy strategy rules into a new research implementation. Keep production defaults and the full application path unchanged.

The hot path is buffered recorded input → timestamp/indicator availability → detector → shared strategy calculation → shared position monitoring → simulated execution/accounting → incremental metrics. No per-tick RPC, NATS, application database query, database projection, actor reconstruction, broker connectivity, synchronous UI call or journal fsync is permitted in that path. File reads and checkpoints remain bounded and measurable.

Replace test-output/DLL dependencies with supported input adapters and domain-owned indicator calculations. Preserve the exact original asymmetric detector policy and the versioned three-policy rules. Indicator reuse must preserve bar boundaries, scheduled gaps, warmup, availability delay and no-lookahead checks; never silently replace production timing with immediate completed-bar visibility.

Freeze the parameter bundle at admission. Parameter changes create another run. Build the six-month guard and recent-failure context using completed prior sessions, with the same eligibility/source rules as the selected strategy version. Imported initial context is independently fenced to dates preceding the scored range. Do not read future summaries from an all-years research extraction. Training/calibration/warmup and scored date ranges remain distinct in both results and exports.

Retain chronological state across sessions/rollovers. One open ES position is a portfolio-level constraint, not one per policy/partition. The supported default is an ordered single-portfolio run. Parallelize independent experiments first; parallel day/year execution requires explicit, verified starting-state/history snapshots and equivalence with continuous replay. Do not partition away dependence to manufacture speed.

Use explicitly versioned simulated fills, fees, slippage, next-eligible-event timing, stop-gap rules, tie ordering, sizing and margin/risk behavior. Initial compatibility mode reproduces the archived research convention and is labeled as such; quote-based execution requires actual qualified quote coverage. Risk or execution differences from Application must be disclosed and independently testable, never hidden to match research P&L.

Record immutable run configuration/source/code identities, trade/decision/execution events and daily checkpoints in a run-owned file journal. Buffer writes and persist only the evidence needed for reproducibility; do not recreate the whole application's per-tick storage graph. Simulated facts have their own types and provenance. Never fabricate accepted application fill IDs or ledger journals to reuse an accounting adapter. Reuse/extract tested numerical metric reducers behind separate valid adapters.

Do not weaken actor/event-sourcing conventions in production. Application commands, events, projections and DbContext ownership remain in their current layers. Research is an explicitly separate deterministic simulation host of shared domain calculations. Resume is not implied by checkpoint files: interrupted runs are partial/stopped; first release may restart from the beginning in a new run directory. Recovery/resume requires a separate complete-state equivalence test before it is exposed.

## 5. Performance and optional Rust engine

An hour or less for multiple years is a **target requiring measurement**, not an accepted capability. The archived two-year raw-trade set has 238,130,273 observations: approximately 66,147 observations/second are needed for replay alone within one hour. A larger range needs proportionally greater throughput. Archive preparation, warmup/context construction, replay, metrics, finalization and UI overhead must be measured separately and end-to-end.

Benchmark Release builds on the same machine/input/strategy/execution profile: quiet session, busy session, full month, one year and the available two-year tick set. Repeat representative short benchmarks at least three times; report dispersion, CPU, allocations/GC, peak memory, rows/second and wall time. Distinguish cold archive preparation from repeated prepared-input replay; publish the actual scope of an under-one-hour claim. Keep bar and tick reports separate. No speed claim may depend on skipped events or changing strategy semantics.

First optimize measured C# costs: buffered binary inputs, one-time source validation/preparation, timestamp/calendar lookup, bounded collections/state copies, indicator cadence, serialization/hashing, and buffered result writing. Any optimization to shared calculation code requires strategy/event equivalence and application regression coverage. UI-on and headless results must match exactly; target UI overhead ≤5% median on a representative long run, and investigate any failure rather than silently reducing correctness coverage.

Only after the C# benchmark/correctness baseline is frozen, decide whether a Rust equivalent is justified. The Rust UI does not imply a Rust strategy engine; these are independent choices. If needed, implement Rust behind the same versioned Research input/output contract and keep C# as the oracle and fallback. Use integer nanosecond timestamps, explicit ES price/quantity/currency representation and documented rounding; preserve ordering, detector asymmetry, threshold locks, indicator availability, history/filters, fills and capacity. Floating indicator tolerances must be declared in advance; threshold crossings, candidate decisions, trades and monetary results must match on common inputs. A small numeric difference cannot be waved through if it changes a trade.

Codex-generated updates still require frozen fixtures, randomized/mirrored boundary cases, full-corpus differential tests and source/version fingerprints. A C# strategy change invalidates that Rust version until parity is requalified. No automatic preference for Rust based only on expected speed; enable it only after measured benefit and parity pass. Application continues to validate its actual C# path.

## 6. Phased implementation and acceptance

| Phase | Work | Required tests and exit evidence |
| --- | --- | --- |
| **B0 — Freeze scope and contracts** | Inventory current UI/transport and three-policy/indicator/execution seams; freeze canonical input, engine identity, accounting and metrics contracts; retain current evidence and label unfinished Application gates. | Contract tests separate simulated from accepted fills; frozen baseline identities, chronological/calibration boundaries, field coverage and source availability verified. No claim that saved reports qualify new binaries. |
| **B1 — Shared shell and mode separation** | Add Application/Research selections; move/reuse the current date-range UI as Research; give Application one trading-day input. Keep two public VS Code launch entries and start only the selected execution path. | Rust UI and launcher tests: switching is read-only, mode/generation fencing, invalid range/day, no wrong controller/API, no eager full-stack startup for Research, exclusive-owner rules retained, explicit stop/join on mode change. |
| **B2 — C# Research runner** | Replace research artifact dependencies with supported local input and indicator/context adapters; call shared calculations; add deterministic time/rollover/session processing and cancellation. | Unit/integration tests for each strategy, no-lookahead, warmup gaps, availability, DST/early close/rollover, filter history and month boundaries, duplicates/out-of-order input, missing coverage and combined one-position capacity. Fresh generated context checked against the frozen reference. |
| **B3 — Simulated execution and metrics** | Parameterize execution/cost/sizing assumptions, incremental accounting, trade journals and complete daily equity series; export standard results. | Independent hand-calculated long/short/stop-gap/target/fees/slippage examples; no double charging; deterministic tie/next-event fills; no-trade/open/closed/partial cases; drawdown and Sharpe/Sortino definitions; partial-stop outputs; continuous-run replay reproducibility. |
| **B4 — C# speed gate** | Add reproducible benchmark commands and profile actual hot paths. Optimize C# before making a Rust decision. | Quiet/busy/month/year/two-year runs with exact counts, no lost inputs, repeat timings and memory; baseline vs optimized trade/event equality; separate cold/prepared timing. Record whether the target is met and the remaining bottleneck. |
| **B5 — Research charts and expanded metrics** | Bind the current chart/Results presentation to typed Research snapshots; price/ITI and positions, equity/P&L, bottom metrics and retained tree/export. | Headless/UI exact-result parity; ≤5% median UI-overhead target; bounded snapshots/page memory; slow/disconnected viewer does not stall replay; final snapshot retained; current/stale generation fencing; zoom, trade markers and metric rendering tests. |
| **B6 — Application position grid and details** | Implement the grid in §3.2 using committed owning projections/API queries. Add captured DC/entry indicators and exit details where absent; small summary plus system-validation panel. | Real emulator round trips for all three strategies; multiple/partial fills, open positions, fees-once, multiplier, net outcome, timestamps and weighted prices; DC vs entry indicator provenance; unavailable evidence; row/detail identity and pagination; no UI-calculated substitute for authoritative P&L. |
| **B7 — Matched-day validation and full application** | Compare selected historical Research/Application days with matched inputs and explicit execution differences; complete the outstanding genuine full-day and lifecycle/recovery gates from the Application plan. | Same indicators/detector/candidates when conventions match; trace each trade discrepancy to timing/fills/risk rather than accept aggregate P&L alone. Full-day startup readiness, automatic open/close, required projections/outboxes, released subscriptions, financial reconciliation and shutdown audited. Valid NoTrade/rejection stays distinct from error. |
| **B8 — Conditional Rust engine** | If B4 shows a useful need, implement the same Research calculation/execution contract in Rust; otherwise document that C# meets the target and defer this phase. | Differential tests at input/event/candidate/trade/metric levels, adverse numeric/rounding/timestamp cases, complete bar and tick corpora; benchmark against C# on the same hardware. C# fallback retained; Rust selectable only when qualified. |
| **B9 — Delivery and operational verification** | Publish mode-specific documentation, reproducible commands, artifact retention and the measured speed/correctness report; provide a manual weekend Application run procedure. | Clean Research startup without application infrastructure, controlled cancellation/failure and fresh rerun, retained outputs, launcher/Development regression checks and rollback rehearsal. A repeatable manually triggered full-day Application verification remains available; no scheduled automation is created by this plan. |

Phases B1 and B2 can be developed independently after B0. Metrics and grid read-contract design may also proceed in parallel. Public stack changes and genuine Application runs require one lifecycle owner. B4 must precede any Rust implementation decision; B7 must not be declared complete from a fast Research pass.

## 7. Rollback and release safeguards

- Preserve original run artifacts, journals and source archives; do not rewrite history to make either mode pass.
- Make Application read-projection additions/schema changes additive and follow existing DbContext/actor conventions. Preserve old readers or version the contracts where required.
- Keep prior launcher/UI/worker packages and their configuration. Promote a matched set only after applicable tests; restore it on failure without resetting unrelated stores.
- Separate output roots by mode/run/configuration/engine. Failed and partial results remain visibly failed/partial and cannot overwrite a completed run.
- Research has no provider/broker credentials or paths to Development mutation endpoints. Application retains dedicated Backtesting service instances and emulator-only permissions. No paid acquisition, live orders or automatic Development shutdown is introduced.
- Existing Application P0–P9 qualifications remain visible until independently satisfied. A fast engine, a clean UI or a profitable result does not prove full-system correctness.

## 8. First release outcome

A user can choose a date range and run the shared C# strategies with optional lightweight Research charts and expanded metrics, with measured performance and reproducible outputs. The same Backtesting shell offers an Application day selector and an authoritative executed-position grid for full-system validation. A Rust Research engine is enabled only if it is both demonstrably useful and equivalent to the qualified C# reference.
