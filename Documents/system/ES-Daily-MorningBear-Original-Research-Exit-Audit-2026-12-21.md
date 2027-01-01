# Original Morning Bear research and DD2000 comparison — 2026-12-21

## Finding

The original research behind the user's recollection was located in `C:/repos/IFM/.test-results` and traced to the December 10, 2026 conversation in the preserved Windows profile. It did remove the ATR price trailing stop and compare $3,000 then $2,000 per-trade drawdown exits. The saved source implements both dollar variants from **peak marked P&L**, not a fixed maximum loss from entry. The improvement recalled by the user is verified: DD2000 increased profit and reduced drawdown relative to DD3000 in both 12-month periods.

No separate fixed-loss-from-entry Morning Bear experiment was identified in the inspected original study sequence, Morning Bear research sources, archived conversation or restored research artifacts. This is a bounded search finding, not proof no other copy exists. Do not label a newly authored fixed-loss test as recovered original research.

This audit resolves the open provenance question in exit-study design revision 0.2. The earlier proposed study is not executed, no new maximum-loss budgets are selected, and DD2000 remains the unchanged reported baseline. No application or research code changed. DR1/SB1 are preserved; Development and financial lifecycle tests remain stopped. Overall implementation status stays 13/20 (65%).

## Original sequence

1. Original 1x ATR, 2x ATR and None comparison: `es-morning-bear-atr10-stop-width-two-raw-years-v1`. None disables the ATR price stop while retaining native extension and session-cutoff exits. Both ATR variants trail the best post-entry price; the ATR distance is locked at entry and rounded upward to an ES tick.
2. The winner audit in that original study reported 56 accepted no-stop winners, maximum intratrade peak drawdown $2,587.50; 55 stayed below $2,000 drawdown. This was not a maximum entry-loss calibration.
3. On December 10 at 20:57:01 UTC, the user requested no trailing stop with a $3,000 maximum drawdown exit. The immediate research response explicitly described a peak-to-trough exit with no **ATR** trailing stop. Files: `es-morning-bear-atr10-dd3000-two-raw-years-v1`.
4. At 21:04:51 UTC, the user requested $2,000 instead, unchanged entries/costs and comparison against $3,000 and 2x ATR. Files: `es-morning-bear-atr10-dd2000-two-raw-years-v1`.
5. The December 11 clarification translated $2,000 to a 40-point trailing distance for one ES. The later implementation instruction expressly preserved ATR>=10 and $2,000 trailing drawdown. That is historical evidence only; it does not authorize a change during this no-code investigation.

Selected original messages, line numbers, timestamps and the archival file hash are retained in the new audit evidence `original-research-history.json`. No original conversation file was modified.

## Exit formulas actually saved

For one ES short, integer-cent open mark is `(entryQuarterTicks - currentQuarterTicks) * 1250 - floor(roundTripCostCents / 2)`. Running peak is `max(0, all open marks observed so far)`. DD2000 exits at the first original raw record with `peak - mark >= 200000`; DD3000 uses `300000` cents. The remaining half costs apply to the close. After a favorable peak, the budgets correspond to approximately 40 and 60 ES points of giveback. Preserve the initial-zero/cost convention rather than substituting a superficially equivalent price formula.

An actual fixed $2,000 entry-loss rule would instead compare current marked loss against the entry anchor without moving that anchor after profits. That rule was not present in the located research runs.

All variants retain original asymmetric fixed15/DC-50% entries, strongly bearish completed EMA state at DC, signal-time completed-five-minute ATR>=10, next-original-record entry fill, native downward-extension exits and the 15:55 Eastern / 12:45 early-session cutoff. A new DC or later EMA change is not an exit. Risk stop has priority on a stop/extension tie. Original row ordering, one-ES admission and costs remain unchanged; gaps and closing costs can exceed the trigger budget.

## Results verified from original accepted trades

These are **Morning Bear-only, one-ES capacity comparisons** on the original same 83 candidate entries, with capacity independently recalculated for each exit policy. The accepted population changes with exit timing. They are not new combined-four-strategy results for the alternative exits. The DD2000 73 accepted trades match the 73 Morning Bear trades underlying the previously reported 428-trade combined portfolio.

### December 2024-November 2025

| Policy | Trades | Wins/losses | Win rate | Net profit | Maximum drawdown | Worst trade | Profit factor |
|---|---:|---:|---:|---:|---:|---:|---:|
| No price/dollar stop; extension/cutoff only | 33 | 29/4 | 87.88% | $3,614.00 | $9,290.50 | -$6,629.50 | 1.2659 |
| 2x entry ATR price trail | 37 | 29/8 | 78.38% | $6,733.50 | $4,263.50 | -$2,942.00 | 1.7281 |
| $3,000 peak-P&L drawdown | 34 | 30/4 | 88.24% | $9,559.50 | $3,876.00 | -$2,804.50 | 2.1740 |
| $2,000 peak-P&L drawdown | 36 | 31/5 | 86.11% | $10,775.50 | $3,535.00 | -$1,804.50 | 2.4766 |

### December 2025-November 2026

| Policy | Trades | Wins/losses | Win rate | Net profit | Maximum drawdown | Worst trade | Profit factor |
|---|---:|---:|---:|---:|---:|---:|---:|
| No price/dollar stop; extension/cutoff only | 34 | 27/7 | 79.41% | $8,759.86 | $3,587.50 | -$1,492.00 | 2.4738 |
| 2x entry ATR price trail | 38 | 29/9 | 76.32% | $5,666.88 | $2,580.42 | -$1,591.98 | 1.5886 |
| $3,000 peak-P&L drawdown | 35 | 28/7 | 80.00% | $3,042.86 | $6,176.88 | -$2,829.50 | 1.2503 |
| $2,000 peak-P&L drawdown | 37 | 30/7 | 81.08% | $4,583.88 | $4,031.36 | -$1,829.50 | 1.3992 |

### Full two years

| Policy | Trades | Wins/losses | Win rate | Net profit | Maximum drawdown | Worst trade | Profit factor |
|---|---:|---:|---:|---:|---:|---:|---:|
| No price/dollar stop; extension/cutoff only | 67 | 56/11 | 83.58% | $12,373.86 | $9,742.50 | -$6,629.50 | 1.6334 |
| 2x entry ATR price trail | 75 | 58/17 | 77.33% | $12,400.38 | $4,263.50 | -$2,942.00 | 1.6569 |
| $3,000 peak-P&L drawdown | 69 | 58/11 | 84.06% | $12,602.36 | $6,176.88 | -$2,829.50 | 1.6208 |
| $2,000 peak-P&L drawdown | 73 | 61/12 | 83.56% | $15,359.38 | $4,031.36 | -$1,829.50 | 1.8179 |

## What caused the differences

DD2000 versus DD3000 adds $1,216.00 in the older period and $1,541.02 in the newer period, totaling **$2,757.02**. Two-year maximum drawdown falls from $6,176.88 to $4,031.36. Matching identical accepted entries contributes $1,037.50; four additional accepted trades contribute $1,719.52. Both bridges reconcile exactly to $2,757.02. Thus the improvement was not merely a static adjustment to the original losses.

DD2000 versus None adds **$2,985.52** overall: $275.00 from changed exits on shared entries and $2,710.52 from six additional winners admitted after earlier exits. Two very large older-year losses were reduced, but several newer-year losses were locked in before partial recovery. The newer year alone earned $8,759.86 with no stop versus $4,583.88 with DD2000; do not describe the dollar stop as beating no-stop profit in every period.

Of the 56 originally accepted no-stop winners, DD3000 preserves all 56 unchanged; DD2000 preserves 55 and converts April 11, 2025 from +$483.00 to -$642.00. Earlier exits admit two additional winners under DD3000 and six under DD2000. These counts are accepted no-stop winners, not all 71 winning candidate paths before capacity.

DD2000 beats 2x ATR by $2,959.00 over the full period, but 2x ATR is better in the newer year: net $5,666.88 versus $4,583.88 and drawdown $2,580.42 versus $4,031.36. The saved evidence supports the specific DD3000-to-DD2000 comparison; it does not prove that reducing every stop/loss budget monotonically improves results.

## Verification and preservation

- All 38 entries in the three original artifact hash manifests match; the manifests themselves are also pinned.
- Same original 83 candidate entry identities, entry prices/timestamps, costs, contract and ATR observations across all four policies.
- Independent read-only raw reconstruction of all 83 None, 83 DD2000 and 83 DD3000 paths: original entry/exit timestamps/prices, gross/net, extrema and local drawdown match exactly. Both dollar first crossings are checked against the complete untruncated no-stop paths. No native detector or new alternative strategy was run; the original verified no-stop extension/cutoff endpoints remain the control.
- One-position capacity and saved annual/two-year monetary results recomputed from accepted trades for None, 2x, DD3000 and DD2000. The 2x formula and original verification were reviewed; this audit does not claim a fresh raw replay of the ATR trail.
- Original DD2000 data match the isolated frozen reproduction. Original source/manifests and all 41 raw files were rehashed after the audit and remain unchanged.
- No source, package, baseline, database, service or original output was rewritten; no new entry-loss strategy, lifecycle, commit, push or deployment was performed. Only new audit documents/data were written.

Evidence: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/morning-bear-original-research-audit-v1/verification.json`, `original-research-history.json`, and `preservation.json`.

## Consequence for the proposed next study

The original research has been recovered; repeating the $3,000/$2,000 comparison is unnecessary. A fixed maximum loss from entry would be a **new** hypothesis relative to these saved runs. If requested later, its comparison must disable both the ATR trail and peak-P&L drawdown trail, define the loss/fee anchor and use the existing untruncated paths plus capacity recalculation. Do not silently change the selected baseline or treat the previously inspected winner excursion limit as independent validation. No code or new study execution is authorized by this audit.
