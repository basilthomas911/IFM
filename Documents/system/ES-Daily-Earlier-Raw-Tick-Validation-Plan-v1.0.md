# Earlier raw-tick validation of the frozen four-strategy research configuration

**Revision:** 1.0  
**Scope:** Freeze the selected configuration and predeclare validation on January 2022–December 2024, extending the raw-tick study to January 2022–December 2026. This document authorizes no downloads, charges, validation execution, application changes or Development startup. IN04 remains deferred.

## 1. Freeze before examining new outcomes

The selected workload is Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension. Retain all strategy and sizing rules from [selected configuration revision 1.3](ES-Daily-Selected-Research-Configuration-v1.3.md) and [research sizing policy revision 1.1](StoneX-Selected-Research-Tiered-Sizing-Policy-v1.1.md).

In particular:

- Morning Bear retains fixed 15-point waves, DC minus 7.5-point crossings, minimum entry ATR14 of 10 points, DD1750 / 35-point high-water trailing drawdown and its native downward-extension profit exit. Its current completed-five-minute entry EMA20 < EMA50 < EMA200 check remains required alongside original DC qualification. Reject an unqualified crossing; no waiting/retry and no new EMA exit.
- Keep the selected quarterly scaling, Morning Bull extension/tightening rules, monthly calibration algorithm, pressure/H2 filters, entry windows, single-position arbitration and native exit priorities. The executable source/package snapshot is authoritative for exact rounding and sequencing; the summary here does not introduce simplified replacement rules.
- Morning Bear allocation is $15,000 each for its first 15 contracts and $30,000 per additional contract. Other strategies remain $15,000 per contract throughout. Keep 10% target / 5% warning buffers, no additions while open, cost-aware reductions and no loss-triggered day lock.
- Keep provisional modeled fees of $2.19 per executed side plus one adverse ES tick ($12.50) per side, annual 26.5% modeled tax on positive calendar-year trading profit and 15:45 ET flattening with the qualified early-close calendar. Execution observations, full-fill assumptions and reduction timing remain unchanged.
- Preserve calendar-front ES contract selection, unadjusted contract prices, same-contract indicator seed policy and original opening-readiness treatment. Do not introduce a volume-based rollover or recover excluded days differently while scoring this freeze.

**Freeze algorithms and parameters, not future fitted numbers.** New months require causally recomputed Morning Bull calibration cuts; new quarters require their own first valid ES price and preceding-quarter mean observed one-second closes. These deterministic updates are permitted. Choosing new quantiles, windows, stops, thresholds, strategy subsets, buffers or exclusions after reviewing outcomes is not.

The [freeze record](D:/IFM/Backtesting/Research/research-freeze-earlier-raw-validation-v1/freeze.json) identifies the exact profile/policy bytes, rule sources, core C# assemblies, reference outputs and their hashes. Snapshots are write-once research artifacts. Verify them at preparation/admission boundaries; no new hashing, serialization or SQL is introduced into the strategy hot path.

## 2. What is genuinely new evidence

| Interval/material | Exposure classification |
|---|---|
| January 2022–November 2024 raw tick paths | New raw-resolution validation where not previously inspected; confirm exact exposure from the inventory before scoring |
| Earlier 2022–2024 one-second bars | Already examined in prior research; not an untouched market-regime holdout |
| December 2024 raw ticks | Previously used in the original raw study and early-2025 calibration; not a new holdout |
| January 2025–December 2026 | Development/selection reference; multiple earlier strategy and sizing experiments used these years |

Call the exercise **earlier-history/raw-resolution validation**, not a completely untouched three-year out-of-sample proof. Create a date/source exposure ledger before scoring, retaining prior-inspected dates rather than silently replacing them. Report new raw dates, prior-exposed December 2024 and the full three-year block separately. More history does not erase earlier parameter selection.

## 3. Data and causal history requirements

Inventory local archives first. Prepare a complete cost/coverage request plan before any purchase; obtain a separate approved budget before new paid downloads. No download budget is granted by this document. Preserve existing source archives and receipts; place new acquisitions in isolated versioned storage.

Required scored data are genuine ES trade ticks covering every required session from January 2022 through December 2024, including overnight observations needed by the existing indicator/wave preparation. Keep event timestamp, provider ordering, instrument/contract identity, price and size. Record source version, byte/hash receipts, gaps, reversals, duplicates/corrections and counts. Preserve the qualified normalization policy; do not silently synthesize, interpolate, resample to one-second trading observations, deduplicate or fill unavailable tick history with bars.

Acquire or qualify **pre-2022 context** before the first scored session:

- January 2022 Morning Bull calibration needs July–December 2021 training waves and their causal features/guard samples, generated with the frozen algorithm. Additional earlier indicator seeds must precede the first training wave; July 1 is not a sufficient acquisition boundary by itself.
- Quarter 1, 2022 scaling needs October–December 2021 observed one-second closes under the same contract convention, plus the first valid price of the new quarter. Denominator weighting remains equal per observed second, not per tick or volume, with no forward filling.
- Prepare the existing last-2,000 completed five-minute, same-contract indicator bars for each daily input. Reuse once prepared; do not import a future contract's prices into the current contract seed. Older one-minute/bar fallback is allowed only where the frozen seed recipe explicitly permits it, with lineage disclosed; scored strategy observations remain raw ticks.
- H2 needs the preceding five eligible sessions of the appropriate clock/direction wave history, including resolved-failure facts. Do not start with empty/default pressure state or substitute later history.

Determine the exact earliest acquisition date from these requirements and per-contract coverage, provisionally planning context from at least June 2021 and extending backward if required. Record actual readiness before admitting January 2022. A missing prerequisite blocks the affected qualification; it is not a strategy No Trade and cannot be repaired by future data.

Verify historical exchange calendars, DST/timezone conversion, early closes and actual raw-symbol mappings. Keep holidays, expiration/roll days, missing-data exclusions and first-observation readiness failures in a complete session ledger. Reconcile every requested session to a scored, closed-market or explicitly excluded status. No outcome-based exclusion is permitted.

## 4. Existing-baseline control and the 2024 history bridge

Before scoring earlier outcomes, reproduce the existing selected January 2025–December 2026 compounded control using its **original prepared inputs**. It must match all six saved financial datasets, 452 entries, $449,503.58 trading net PnL, $119,118.45 tax, $380,385.13 ending after tax and $73,675.50 maximum trading dollar drawdown. Verify Calmar 8.895687259831487 and Sharpe 2.992109978077534 within numerical tolerance. Preserve the original result, not a newly substituted baseline.

Establish a new fixed-one-contract reference for 2025–2026 under these exact selected rules and costs, since older one-contract studies used different configurations/costs. Label this as a new measurement; do not claim it already has the same qualification as the selected compounded result.

**A uniform five-year replay may change the 2025–2026 segment without changing any strategy rule.** Previously, parts of 2024 calibration/quarter history came from bars. New raw 2024 history can change wave counts, fitted cuts, seeds and pressure facts used in early 2025. Treat this as an explicit input-resolution bridge:

1. Retain the exact original-input control above.
2. Recompute the uniform five-year history causally with the frozen input rules and new source lineage.
3. Compare the 2025–2026 segment trade by trade: quarterly anchor/denominator, monthly cut, readiness, DC/wave identity, entry qualification, entry/exit observation and per-contract outcome. Attribute financial differences separately to source/decision changes and accumulated capital/tax/quantity changes.
4. Publish both results. Never overwrite the old baseline or call different input histories exact parity.

Do not splice preaccepted 2025–2026 trades into the new five-year account and describe it as one uniformly prepared walk-forward replay. Reusing prepared data is encouraged; inherited causal state must still be correct at the boundary.

## 5. Two primary financial runs, without annual resets

Use the existing qualified offline C# detector/indicator components and research financial/risk path. This plan does not require a new engine, UI, database, broker adapter or Rust implementation. Future work may need isolated research date-range/data bindings because current drivers contain finite date fences. Qualify those adapter changes against the frozen control before scoring; any required strategy-rule change is a new version and cannot be slipped into this freeze.

| Mode | Position quantity | Capital and tax |
|---|---|---|
| Fixed one-contract | Cap every otherwise fundable entry at exactly one ES contract; no quantity growth | One shared $50,000 account from January 2022; same financial protections/costs and annual 26.5% modeled tax; report pre-tax trading PnL separately from after-tax capital |
| Selected compounding | Whole quantities funded by the selected per-strategy allocation, buffers and cost reserves | Separate shared $50,000 account from January 2022; carry after-tax equity forward with no annual or 2025 reset |

Keep single-position/pending ownership, strategy exits and risk reductions active in both modes. If a one-contract entry becomes unfundable or financial protection closes it, record that fact; do not simulate an unfunded position to preserve a desired trade count. Fixed-size results then describe the funded one-contract path, and any divergence from purely geometric candidate outcomes must be disclosed. Neither mode reinvests profit by adding while open.

Prepare inputs once and reuse them across modes. Two chronological January 2022–December 2026 passes provide all annual results, the earlier three-year prefix and the full five-year results. The prefix must agree with its corresponding run/checkpoint; do not repeat initialization to generate each table. Intermediate results must not influence rules in the remaining years.

The new 2025–2026 continuation starts with the account/state inherited from 2022–2024. Its dollar results are not directly comparable with the independent original study starting at $50,000 in January 2025. Compare signal/unit-price geometry and capital effects separately. Keep the no-hard-cap research assumption, disclose maximum quantities and the first exceedance of 15/30/100 contracts, and make no institutional-execution or above-15 broker-margin qualification claim.

## 6. Execution order and completion gates

| Gate | Required step and evidence |
|---|---|
| V00 — freeze | Record selected profile/policy, source/package snapshots and reference hashes before earlier outcome inspection. Completed by this documentation task; no validation execution implied. |
| V01 — coverage | Inventory archives/prior exposure, calendar/roll coverage, required prehistory and estimated acquisition cost. Approve any paid purchase separately. Reject unexplained gaps or silent bar substitution. |
| V02 — controls | Reproduce the exact selected two-year compounded control; qualify fixed-one-contract reference and any isolated date/data adapter. No earlier outcome-driven tuning. |
| V03 — preparation | Build and cache raw/one-second/five-minute inputs, causal monthly cuts, quarterly factors and preceding-session H2. Verify lineage and readiness before the first scored observation. |
| V04 — earlier scoring | Evaluate January 2022–December 2024 chronologically under the frozen rules. Record every accepted/rejected candidate and the financial fills/reductions. Do not stop at an unattractive strategy result or replace bad dates. |
| V05 — five-year continuation | Continue both modes through December 2026, retaining state and tax. Produce the 2024 input-resolution and 2025–2026 financial bridge above. |
| V06 — qualification/report | Independent raw-mark/fill accounting, causality/overlap checks, yearly/three-/five-year tables, exposure labels and favorable/mixed/adverse findings. Archive all results, including failed economic tests. |

During later execution, a data/correctness blocker can pause the affected qualification. A genuine losing result is a finding, not an implementation fault to fix by tuning. No new parameter search, strategy ablation, noise-model calibration or execution-policy change belongs in the primary validation.

## 7. Reports and metric definitions

For each strategy and the combined portfolio in **each calendar year**, the earlier three-year block, the full five years and the prior-exposure subsets, report:

- Trading net PnL, gross profit/loss, costs, trade count, winners/losers, win rate, average/largest winner and loser, and per-initial-contract outcomes.
- Maximum marked dollar/percentage drawdown with dated peak/trough and strategy contributions, worst daily drawdown, time under water and recovery/not-recovered status.
- Sharpe and Calmar on the same actual shared-capital basis: net daily trading PnL / shared day-opening equity, eligible zero-trade days retained; Sharpe annualized with 252 periods and zero risk-free assumption; Calmar uses annualized linked growth and raw-mark index percentage drawdown. Exclude tax withdrawals from trading returns/DD. Mark undefined values N/A, not zero.
- Net trade skew per initial contract and separately actual-dollar skew; retain actual costs/reductions. Use the existing descriptive near-zero convention and report coefficients/sample counts, not claims of statistical significance.
- Starting/ending equity, annual tax, after-tax return/CAGR, last/max/next funded quantities by strategy, quantities reduced, funding rejections, native/full/partial close reasons and flatten lateness. Margin/buffer reserves are not expenses.
- Concentration by strategy/year/trade, rolling 12-month results and no-trade/exclusion explanations. Aggregate masks must not hide an unprofitable older block behind the profitable development years.

Retain one-contract and compounded tables side by side. Per-strategy contribution indices are not independently funded accounts and must not be compared with a differently based portfolio metric. Preserve all trade-level data needed for reconciliation.

## 8. Predeclared interpretation and risk acceptance

**Technical qualification** requires unchanged frozen economic rules; complete declared data lineage; no future data in calibration/quarters/indicators; no entry from unavailable facts; correct ordering, costs, fills, quantities, reductions and tax; single-position ownership; and reconciled PnL/drawdown/metrics. A correct negative result can pass technical qualification.

**Primary historical profitability test:** report whether the January 2022–December 2024 pooled portfolio has positive costed trading PnL in the fixed-one-contract mode, and whether the same block's compounded account ends above its $50,000 start after annual tax. Report both tests separately. Passing both supports wider historical profitability; one passing and one failing is mixed evidence; neither passing is adverse evidence. Publish annual and strategy losses even when pooled tests pass. Full-five-year profit alone is not sufficient to claim earlier-history validation.

These are evidence classifications, not a claim that this one threshold establishes statistical robustness. No requirement that every strategy or every year be profitable is introduced, and no arbitrary minimum trade count is used to manufacture a pass. Sparse strategy samples are explicitly labelled insufficient for strong inference.

**Risk acceptance is not automatically assessed.** The user has not supplied numerical live drawdown/execution acceptance limits. Report the frozen two-year reference beside the new percentage/unit-risk results; do not turn its $73,675.50 drawdown into an arbitrary five-year dollar cap, and do not invent an approved risk tolerance after seeing outcomes. Larger compounded dollar drawdown can follow larger capital; still disclose actual loss severity and funding failures. Any live qualification needs separate agreed risk/execution limits and confirmed broker terms.

If results are disappointing, keep this version frozen and report them. A proposed adjustment becomes a new explicitly versioned research branch; the newly inspected years cannot then be relabelled untouched holdout data. Prefer further unseen/forward evidence over repeated tuning on the same five years.

## 9. Preservation and current authorization

Preserve DR1/SB1/V33/V8/R24, all prior studies, raw archives, profiles and receipts. No mutation of IFM databases, broker data or active source trees. Keep Development stopped, IN04 deferred and full crash recovery outside scope. No downloads, new costs, tests or replay execution are started by this plan/freeze task. Future implementation/execution is a separate instruction.

The present deliverables are the frozen selection/package manifest, [selected configuration revision 1.4](ES-Daily-Selected-Research-Configuration-v1.4-Frozen.md), this plan and their verification receipt.
