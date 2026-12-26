# Morning Bear exit-rule study — revision 0.2: maximum loss, no trailing stop

Status: corrected exploratory design. This supersedes the exit-study configuration and adoption proposals in revision 0.1. Its forensic raw-path evidence is retained unchanged. No application or research code changed; no alternative exit simulation ran. Development and financial lifecycle tests remain stopped. DR1/SB1 and all original baselines remain preserved. Overall implementation acceptance: 13/20 (65%).

## User clarification and correction

The user's previous research removed trailing stops, allowed volatile bearish pullbacks to recover, and controlled risk with a maximum loss from entry. The user reports that reducing that maximum-loss budget improved overall Morning Bear results, while retaining a high proportion of winners and substantial losses when the maximum loss was reached.

Revision 0.1 proposed adding tighter initial-loss triggers while retaining DD2000 trailing drawdown. That tests a different hypothesis and is withdrawn as the recommended study. Neither trailing drawdown nor ATR trailing distance should remain enabled in the corrected fixed-maximum-loss candidates. Do not add entry filters, timeouts, profit locks or ML to this first comparison.

## Definitions that must remain distinct

- **Maximum loss from entry:** fixed adverse P&L boundary relative to entry. It never moves upward because the trade was previously profitable.
- **Trailing drawdown:** loss from the highest marked P&L since entry. This can close a recovering trade even when its loss from entry is modest.
- **Winner MAE:** largest adverse P&L below entry on a path eventually classified as a winner, including the legacy accounting convention. This is the relevant retrospective quantity for studying a fixed entry-loss limit.
- **Winner local drawdown:** largest fall from a prior equity peak on a winning path. It may be much larger than MAE and is not the same measurement.
- **Portfolio maximum drawdown:** decline of the combined cumulative equity curve. It is not a per-trade stop budget.

## What was verified in retained research

The retained original four-strategy 428-trade report still uses the variant named DD2000: a $2,000 peak-marked-P&L trailing drawdown. The original implementation note and protocol explicitly say so. It must not be relabeled as a fixed maximum-loss test.

The retained no-price-stop variant contains 83 original candidate Morning Bear paths. Of these, 71 end profitably before capacity selection. Its profitable paths have maximum recorded MAE **$1,527.25**, but maximum local peak drawdown **$2,587.50**. The separately capacity-selected no-stop set has 67 trades and 56 winners, with the same two excursion maxima. Candidate counts and accepted counts must never be mixed.

A concrete matched original candidate demonstrates the user's concern: April 11, 2025, SignalRow 304830. Without the stop, its final net is **+$483.00**, minimum recorded P&L **-$1,402.25**, and local drawdown **$2,587.50**. DD2000 closes that same entry at **-$642.00**. The trailing rule turns an eventual winner into a loser. The earlier investigation correctly described the truncated DD2000 path, but that path alone cannot define the set of eventual recoveries after the stop.

These are existing saved outcomes, not new simulations. They verify the distinction and one mechanism. They do not verify the user's entire earlier maximum-loss parameter study; that specific saved fixed-loss run and amount have not yet been identified in the inspected artifacts. No claim is made that every smaller maximum-loss budget improves results.

## Corrected small study

Preserve the original DD2000 report as a reference/control, not the intended fixed-loss design. First recover and pin the user's existing fixed-maximum-loss study and risk amount if available. Do not repeat an already completed parameter sweep. If that artifact cannot be located, record the fixed-loss comparison as new exploratory work and explicitly agree its small risk-budget set before any simulation.

Only these experiment roles are needed:

| Role | Rule | Purpose |
|---|---|---|
| Original reference | Existing DD2000 trailing exit, unchanged | Reproduce the published 428-trade numbers and explain differences |
| No-stop diagnostic reference | Original extension and session-cutoff exits, no trailing/initial-loss stop | Retain complete recovery paths and measure untruncated winner MAE; not a deployment recommendation |
| Fixed-loss candidate(s) | Original extension/cutoff plus fixed maximum loss from entry; **all trailing stops disabled** | Reproduce the user's existing risk budget, then compare at most one previously specified smaller budget |

If the user's saved study already supplies the two risk budgets, reuse them exactly. Otherwise the numeric values remain **not selected**. Do not silently reuse $1,000/$1,500 from the superseded study. Do not choose a cap immediately above $1,527.25 and claim validation: that number is an observed outcome of this already-inspected full sample.

Any threshold estimated from winners must be calculated from untruncated paths in the declared calibration period only, frozen before evaluation, with its estimator and monetary convention explicit. Never inspect future winner identity at runtime. Both reported years have already been examined, so retrospective splits are exploratory and cannot create an untouched holdout. Seek new data/future observation before claiming generalization.

## Runtime and accounting definition to freeze before execution

A fixed cap is locked at entry and uses only entry price, current observed price, quantity and the predeclared cost convention. Prefer an explicit projected-liquidation-net-P&L convention (gross minus full frozen round-trip cost) for monetary clarity; if the user's original study used the legacy half-cost open mark, reproduce that convention instead and label it. Do not mix MAE, trigger and reported loss with different fee conventions. The first observed crossing requests an exit; gaps, latency and costs mean the cap is not a guaranteed final-loss ceiling. No profit-dependent ratchet or hidden trailing rule is allowed.

Keep original entries, completed-bar ATR eligibility, native extension and session cutoffs, tick/source ordering, quantities, entry fills, cost model and overlap arbitration. At a shared raw row, execute one exit, with the fixed risk exit taking priority over extension/cutoff for attribution, preserving original extension/cutoff tie order. The legacy observed-row exit-price model and any next-record/adverse-tick execution sensitivity remain separate comparisons with consistent treatment of all exits/configurations. Unavailable subsequent execution evidence stays unresolved; no invented threshold-price fill.

## Required comparisons and decision record

1. Pin original files and reproduce the selected original references before comparing fixed loss. Use the same 83 original candidate Morning Bear entry paths, not only the 12 truncated losses or 73 DD2000 accepted trades.
2. Compare each matched candidate's original and alternative exit, identifying eventual no-stop winners preserved or prematurely closed, losing paths truncated, reduced giveback, cost/overshoot and final net P&L. Report the recovered-winner set from untruncated paths explicitly.
3. Re-arbitrate all 438 original offers with global one-ES capacity. Earlier or later exits can change the accepted population and the other strategies' opportunities. Record each added/removed trade; reconcile exit economics and capacity changes separately. No queued/replayed signals or invented replacement entries.
4. Report both 12-month periods and the full two years for Morning Bear and the combined portfolio: net profit, expectancy, win/loss counts, average winner/loser, profit factor, worst trade, maximum adverse excursion, intratrade/closed-equity drawdown and the unchanged labeled realized-P&L Sharpe proxy. Drawdown and largest realized loss are separate outputs.
5. The goal is higher overall net profit with controlled loss severity while preserving recoveries. Report any sacrificed winner individually; no substitution of win rate for profit, no assumption that a smaller cap monotonically improves results, and no retrospective threshold exceptions. Show adverse differences by period and execution-stress model instead of hiding them in the two-year total.
6. Freeze a candidate only after explicit review of profit/risk/recovery trade-offs. The original reference remains selected until that decision. No rule adoption or application change is authorized by this document.

## Current status

The baseline and forensic evidence are preserved. Revision 0.1's proposed trailing-plus-loss-cap test is superseded. The original fixed-maximum-loss study must be identified or its two comparison budgets declared before a new study is executed. There has been no new study execution, application/research code change, Development startup or financial lifecycle.
