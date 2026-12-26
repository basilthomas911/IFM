# Morning Bear exit-rule study design — revision 0.1

Status: proposed research protocol, not a selected strategy change. Date: 2026-12-21.

## Scope and preservation

Investigate the original 12 Morning Bear losses and the accepted winners that recovered from adverse price movement. Preserve the original two-year baseline, its source files, trade identities and cost model. This document authorizes no application or research code change and records no alternative exit simulation. Development and financial lifecycle tests remain stopped. DR1/SB1 are not written to. No B3 infrastructure, controller or financial preparation is needed for this study. Overall implementation acceptance remains 13/20 (65%).

The original combined portfolio accepted 428 trades, including 73 Morning Bear trades (61 winners, 12 losers), on 482 comparable dates in December 2024–November 2026. The 17 legacy-excluded dates remain separate. Both 12-month periods have already been inspected, so neither is a pristine holdout.

## Read-only investigation performed

Re-read 41 original Raw12 files (410,466,648 bytes), matched every file to its recorded ReplayHash, and reconstructed 2,172,899 original records between the entry and exit of the 73 accepted Morning Bear trades. Entry/exit raw-row, nanosecond timestamp and price associations match. Gross, net, minimum, maximum and local drawdown match the retained trade records exactly for all 73 trades using integer cents and the original half-cost/open-mark convention. This is forensic baseline verification, not a new strategy run or financial lifecycle.

The evidence is retained in `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/morning-bear-exit-study-investigation-v1/investigation.json`. It includes exact source hashes, trade identities, adverse-threshold rows/timestamps, peak observed before each touch, first subsequent recovery to a nonnegative open mark, and original outcomes. Recorded maximum/minimum P&L include the legacy path's initial zero and final net close. Adverse touches use open mark before the remaining half of exit costs; those definitions must not be mixed.

## Current exit rule

Entry rules remain unchanged: strong-bear setup, fixed 15-point wave threshold, DC 50% entry, 09:30–11:00 signal window, completed-five-minute ATR14 at signal >=10, one ES and the original next-record entry fill.

There is no ATR price stop in the DD2000 baseline. On each original raw price observation, short gross P&L is (entry price - current price) * $50. Open mark subtracts half the original round-trip costs in integer cents. Running peak starts at zero. Exit occurs on the first observed record where peak - open mark >=$2,000, or on the existing native extension/session cutoff if it comes first. The original stop has priority on a same-record stop/extension tie. Full costs apply to the close. A threshold is a trigger, not a guaranteed fill or hard realized-loss ceiling.

All 12 accepted losing trades exited on Drawdown; all 61 winners exited on Extension. All 12 losses have recorded local drawdown around $2,014.74/$2,014.75 after final costs. This matches the retained implementation/accounting; it does not certify live broker stop execution.

## The 12 losses

| Date | Holding minutes | Recorded maximum P&L | Recorded minimum P&L | Final net P&L |
|---|---:|---:|---:|---:|
| 2025-03-11 | 32.03 | $485.25 | -$1,529.50 | -$1,529.50 |
| 2025-04-07 | 2.70 | $460.25 | -$1,554.50 | -$1,554.50 |
| 2025-04-10 | 12.73 | $247.75 | -$1,767.00 | -$1,767.00 |
| 2025-04-11 | 16.47 | $1,372.75 | -$1,402.25 | -$642.00 |
| 2025-04-30 | 26.71 | $210.25 | -$1,804.50 | -$1,804.50 |
| 2026-02-05 | 61.19 | $185.25 | -$1,829.50 | -$1,829.50 |
| 2026-03-06 | 44.78 | $760.25 | -$1,254.50 | -$1,254.50 |
| 2026-06-25 | 17.05 | $185.25 | -$1,829.50 | -$1,829.50 |
| 2026-11-12 | 55.46 | $347.76 | -$1,666.98 | -$1,666.98 |
| 2026-11-17 | 5.16 | $297.76 | -$1,716.98 | -$1,716.98 |
| 2026-11-19 | 46.82 | $185.26 | -$1,829.48 | -$1,829.48 |
| 2026-11-25 | 15.93 | $660.26 | -$1,354.48 | -$1,354.48 |

Nine losses never recorded a favorable P&L of $500. Three reached larger profits and subsequently gave them back. April 11, 2025 is particularly instructive: it crossed -$1,000 early with only +$60.25 prior peak, recovered to a later +$1,372.75 peak, and finally closed at -$642. A tighter initial loss stop could worsen this already-losing trade; savings must be measured trade by trade, not assumed for every original loser.

Losses are not uniformly slow failures: holding durations range from 2.70 to 61.19 minutes. Four losses occurred in April 2025 ($5,768.00 combined) and four in November 2026 ($6,567.92 combined). This is descriptive clustering, not permission to exclude those months or invent a date filter. Three original losers recovered to a nonnegative open mark after their first -$1,000 touch before failing later.

## Recovering-winner controls

| Date | Recorded minimum P&L | Final net winner | Time from first -$1,000 touch to first nonnegative open mark |
|---|---:|---:|---:|
| 2025-02-27 | -$1,139.75 | $1,095.50 | 13.08 minutes |
| 2025-03-05 | -$1,289.75 | $808.00 | 10.08 minutes |
| 2025-04-10 | -$1,102.25 | $1,245.50 | 4.94 minutes |
| 2025-04-17 | -$1,477.25 | $795.50 | 35.65 minutes |
| 2026-03-12 | -$1,527.25 | $183.00 | 24.80 minutes |
| 2026-11-25 | -$1,339.74 | $195.52 | 6.75 minutes |

These six trades total +$4,323.02 at their original closes. Their recovery from first -$1,000 touch to nonnegative open mark ranged from roughly 4.94 to 35.65 minutes. Short patience timeouts could remove some of these recoveries; this study introduces no time stop.

| Observed adverse open-mark level | Original losers touching level | Original winners touching level |
|---|---:|---:|
| -$500 | 12/12 | 18/61 |
| -$1,000 | 12/12 | 6/61 |
| -$1,500 | 9/12 | 1/61 |

The winner crossing -$1,500 was March 12, 2026: recorded minimum -$1,527.25, final net +$183.00. April 17, 2025 is a near-boundary recovery: recorded minimum -$1,477.25, final +$795.50. Therefore no proposed fixed threshold cleanly separates losses from all recoveries, and small threshold adjustments must not be chosen retrospectively to spare an individual winner. Touch counts are not alternative fill prices, P&L forecasts or capacity-adjusted results.

## Small initial experiment set

Run only the following three configurations in a later explicitly authorized research execution. These are coarse, round-number exploratory risk budgets, not optimized thresholds. Do not add more values after seeing the ranking without recording a separate study amendment.

| ID | Rule change | Everything retained |
|---|---|---|
| E0 | None: original DD2000 reference | All baseline data, entries, native extension/cutoff, accounting and arbitration |
| E1 | Add an initial open-mark loss trigger at -$1,500 | Original $2,000 peak-drawdown exit remains; whichever valid exit is first wins |
| E2 | Add an initial open-mark loss trigger at -$1,000 | Same as E1; deliberate tighter-stop comparator to expose the cost of cutting recoveries |

No rule uses the trade's eventual classification, its future peak, final P&L or date-specific exception. A loss trigger reads only current mark, entry price and the already-defined costs. No new indicator, trained model, entry filter, time stop or recovery exception is introduced. Preserve the original strategy rule and frozen inputs as E0; never replace baseline files with candidate outputs.

The initial experiment intentionally does not combine a profit-lock change with an entry-loss change. The giveback cases are documented for a possible second study, after the first comparison. An ATR-scaled stop is also deferred: it adds a different hypothesis and must not be mixed into this small first test.

## Execution and price semantics to freeze before any study run

1. Reproduce E0 exactly first: 83 candidate Morning Bear paths, original candidate identity and entry facts, all 438 combined offers, original 428 accepted trades, and original portfolio accounting. Check both 12-month periods and the combined period. Expected outcomes remain independent comparison data.
2. For a direct same-entry diagnostic, evaluate E0/E1/E2 on the same 73 accepted Morning Bear entries, with no synthetic reentry. Also evaluate all 83 original candidate Morning Bear entries so later capacity changes have a defined source population. No retained loss-only sampling.
3. The two new trigger conditions use the same open-mark convention as E0. Detect the first crossing from actual raw observations, not an ITI approximation. If observed E0 stop and candidate loss stop occur on one record, count one exit, label InitialLoss for attribution; risk exits precede extension/cutoff on a shared record. Extension still precedes cutoff on their original tie. Preserve original row order even when timestamps tie.
4. For the exact research-model comparison, use the original observed-record exit-price convention for every variant, apply original full costs, and label it explicitly. Never assume execution at exactly $1,000/$1,500 or retroactively stop at the threshold price.
5. Add one separate execution-stress overlay for each configuration: detect the event at raw row r, execute on the next raw row r+1 at its actual price with one additional adverse ES tick on that close ($12.50 per contract). The overlay applies to all exit reasons and all configurations, including E0. It is a declared sensitivity assumption, not a validated broker-latency model. Do not execute outside the session/source boundary. If no valid subsequent row exists, classify unresolved/missing execution evidence; do not manufacture a fill or treat the trade as flat. Report these results separately from the legacy-price model.
6. Keep existing entry quantities, fill rules, original costs, contract mapping, source order and calendar. Do not reinterpret an exit price as a bid/ask fill if those source fields are absent. Preserve the existing no-fill next-row reservation, same-row arbitration policy and simultaneous-conflict rejection. No signal queue or replay.
7. After same-entry analysis, re-arbitrate all 438 original offers chronologically with global one-ES capacity for each configuration. Recompute Morning Bear exits for all 83 candidate paths before this step. In the original-price model retain the existing entry signals and unchanged outcomes for other strategies. In the stress overlay apply the same next-record/adverse-tick close rule to the other strategies too, recomputing their exit economics, excursion accounting and busy-until row rather than mixing stressed Morning Bear exits with unstressed peers. Earlier or delayed exits can change which subsequent offers are accepted; name every added/removed trade. Reapply overlap checks against actual close rows. No future-defined or queued replacement entries.
8. Use a new immutable result directory per configuration/model. Reading and transforming historical data must not invoke Development, financial risk/submission actors, emulator orders or full financial lifecycle tests. This first study is research only. Financial execution parity remains a separate later qualification.

## Required result table and review gates

For each configuration and each price model, report the two 12-month periods and all two years for Morning Bear and the combined portfolio. Retain all four strategy contributions after arbitration. Report trade count, accepted offer identities, net profit, costs, expectancy, win rate, average winner/loser, profit factor, largest winner/loser, original-style intratrade maximum drawdown and closed-trade drawdown separately. Retain the existing realized-session-P&L Sharpe proxy and its zero-trade-day convention; do not call it a full marked-equity-return Sharpe.

Include a complete paired original-entry table: original loss reduction or worsening; each original winner converted to a loss; original winner P&L retained; changed exit row/time/reason; time/price overshoot and incremental costs; alternative and original maximum adverse/favorable movement only to their respective exits. Separate changed-exit economics from added/removed-capacity economics. Reconcile both bridges exactly to the portfolio P&L difference. Report losses saved, recoveries sacrificed, other trade changes and stress costs separately, avoiding double counting.

A candidate is only worth advancing if the original model shows (a) a smaller worst realized Morning Bear loss and lower Morning Bear drawdown over the full two years, (b) non-decreasing Morning Bear net expectancy in each 12-month period, and (c) no reduction in combined portfolio net profit and no increase in combined maximum drawdown in either period or the full two years. Also require these directional comparisons against stressed E0 under the execution-stress overlay. Any missing execution evidence prevents an acceptance claim. These are conservative screening gates, not a guarantee that a suitable candidate exists. If improvement requires accepting lower profit for lower risk, show the explicit trade-off for review; do not silently relax the gates.

For recovering winners, retain all 61 identities and list every changed exit, especially the six deep recoveries. The preferred preservation gate is zero original recovering winners converted to losses. The observed touches already show that E1 and E2 cannot be assumed to satisfy this: one and six original winners, respectively, touch their proposed trigger levels. They are diagnostic comparators, not presumed replacements. A candidate converting a winner to a loser cannot be described as meeting the goal of preserving all recovering winners; advancing that trade-off requires explicit review even if aggregate profit improves. Do not silently substitute a net-profit-only objective. A candidate failing the applicable gates leaves E0 selected. No statistically reliable superiority or deployment claim follows from this small sample (73 trades and only 12 losses).

## Validation after the exploratory study

Both reported years and these specific trades have already been inspected. E1/E2 are now data-informed proposals; splitting these same years does not create a new untouched out-of-sample test. Treat results as exploratory, record every attempted configuration (including failures), and seek a later untouched period or future paper observation before changing the selected rule. Do not run a parameter grid or add ML to this first study. Multiple testing can create attractive but fragile backtest results: https://www.davidhbailey.com/dhbpapers/backtest-prob.pdf .

## Next authorized step

Review this protocol. No candidate exit-rule study has been executed, no replacement rule selected, and no application/research implementation changed. A later instruction can authorize the small offline E0/E1/E2 study, with any necessary research-only implementation reviewed separately. Development and financial lifecycle stops remain in force.
