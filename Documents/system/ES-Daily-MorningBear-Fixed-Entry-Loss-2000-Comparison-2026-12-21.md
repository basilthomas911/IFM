# Morning Bear: fixed $2,000 entry-loss trigger versus DD2000

Date: 2026-12-21. Status: completed offline research comparison, not a selected application rule change.

## Result

The fixed-entry-loss candidate improves the older raw-tick year but underperforms DD2000 over both years together, with greater drawdown. It preserves the original recovering winners, but its longer holds reduce capacity for later profitable entries. DD2000 remains the unchanged reference. No application code changed, and Development/financial lifecycle tests remain stopped. DR1/SB1 and every original research baseline are preserved. Implementation acceptance remains 13/20 (65%).

## Exact scope and rule

Use the same 83 original Morning Bear candidate entries, contract/source rows, entry prices, completed-five-minute ATR>=10 eligibility and original per-trade fee/slippage amounts. No entries or indicators are regenerated, optimized or filtered. Original native extension and session-cutoff endpoints come from the independently verified untruncated research paths. The native detector is not rerun.

- **DD2000:** first original observed record where peak open marked P&L (initialized at zero) minus current open mark reaches $2,000. Reference unchanged.
- **FixedEntryLoss2000:** first original observed record where open marked P&L reaches -$2,000 from the fixed entry anchor. No price trail, P&L peak trail, time stop, profit lock or ratchet. Original extension/cutoff exits remain; the risk exit has priority on a same-row tie.

To isolate the exit anchor, both use the original DD2000 accounting: short gross P&L is (entry price-current price)*$50, open mark subtracts half the original round-trip costs in integer cents, and the final close subtracts full original costs. Original modeled costs remain $29.50/$29.48 per round trip according to the original trade record. This is a **$2,000 open-mark trigger**, not a guarantee of a final $2,000 realized loss. At the first observed ES tick crossing the candidate threshold, open loss can be $2,002.25; the remaining $14.75 closing costs make the final loss $2,017.00. No extra slippage was added and no fill was invented at the threshold price.

Execution retains the original research observed-row close-price convention and next-original-record entry fill. Results do not establish live broker fill latency or financial lifecycle durability.

Capacity is recomputed twice: Morning Bear-only one-ES admission, and all four strategies with the same global one-ES limit across all 438 original offers. Original row order, same-row exit/entry treatment, conflict handling and no-queue semantics remain unchanged. No other strategy's entry or exit rule is changed.

## Morning Bear-only comparison

| Period | DD2000 net | Fixed-entry net | Fixed minus DD2000 | DD2000 max drawdown | Fixed-entry max drawdown |
|---|---:|---:|---:|---:|---:|
| Dec 2024-Nov 2025 | $10,775.50 | $11,397.00 | $621.50 | $3,535.00 | $3,338.50 |
| Dec 2025-Nov 2026 | $4,583.88 | $3,200.86 | -$1,383.02 | $4,031.36 | $4,868.86 |
| Full two years | $15,359.38 | $14,597.86 | -$761.52 | $4,031.36 | $4,868.86 |

### Full two-year trade statistics

| Metric | DD2000 | Fixed-entry loss |
|---|---:|---:|
| Trades | 73 | 70 |
| Winners | 61 | 59 |
| Losers | 12 | 11 |
| Win rate | 83.56% | 84.29% |
| Average winner | $559.64 | $563.94 |
| Average loser | -$1,564.91 | -$1,697.67 |
| Expectancy per trade | $210.40 | $208.54 |
| Largest winner | $1,395.50 | $1,395.50 |
| Largest loser | -$1,829.50 | -$2,017.00 |
| Closed-trade max drawdown | $3,231.36 | $4,068.86 |
| Profit factor | 1.8179 | 1.7817 |
| Annualized realized-P&L Sharpe proxy | 1.5762 | 1.3857 |

## Recalculated combined four-strategy portfolio

| Period | DD2000 portfolio net | Fixed-entry portfolio net | DD2000 max drawdown | Fixed-entry max drawdown | DD2000 / fixed trades |
|---|---:|---:|---:|---:|---:|
| Dec 2024-Nov 2025 | $17,237.00 | $17,858.50 | $6,785.50 | $6,998.00 | 189 / 187 |
| Dec 2025-Nov 2026 | $21,714.06 | $20,331.04 | $3,666.26 | $4,503.76 | 239 / 238 |
| Full two years | $38,951.06 | $38,189.54 | $6,785.50 | $6,998.00 | 428 / 425 |

Maximum drawdown uses the same original research intratrade-extrema method, with closed-trade drawdown retained separately in the machine-readable results. Sharpe remains the existing realized-session-P&L proxy, using all 482 comparable sessions including zero-trade dates and sqrt(252) annualization, not a reconstructed marked-equity-return Sharpe. The 17 legacy-excluded dates remain excluded.

## Recoveries versus capacity

All 71 profitable no-stop **candidate paths** keep their natural extension exits under the fixed cap. All 56 originally **accepted** no-stop winners are also admitted and unchanged. These are different populations and must not be combined into one win-rate denominator.

April 11, 2025 recovers from DD2000's -$642.00 exit to a +$483.00 extension exit: a $1,125 improvement on that entry. April 10, 2025 and November 25, 2026 also improve on their original DD2000 exits. Other failures stay open longer and lose more before the fixed cap.

Across entries accepted by both rules, the candidate gains **$587.50**. However, three subsequent DD2000 winners are now blocked while the earlier position is still open:

| Date | Original signal row | Lost later winner |
|---|---:|---:|
| 2025-04-10 | 431289 | $370.50 |
| 2025-04-11 | 348713 | $483.00 |
| 2026-11-25 | 407879 | $495.52 |
| Total | | **$1,349.02** |

$587.50 - $1,349.02 = **-$761.52**. This reconciles exactly for Morning Bear and the combined portfolio. The other three strategies retain their original accepted trades and P&L in this specific comparison. The fixed rule's higher win rate therefore does not translate into higher total profit: it admits fewer trades, retains larger losing trades, and raises drawdown.

This single fixed-$2,000 result does not establish what a smaller fixed loss would do. No additional loss budgets were tested, no parameter was optimized and no new rule is selected. Both years were previously inspected; this is exploratory research, not untouched out-of-sample proof.

## Verification and preservation

- Reproduced all 83 original DD2000 paths from raw records and the exact 428-trade original portfolio before comparing the candidate.
- Independent checker verifies all 83 candidate exits using a constant entry-anchored price boundary, rather than the generation script's cash predicate. It checks first crossings, original entry/cost fields, exit prices/timestamps, extrema and accounting.
- Independently verifies one-position capacity across all 438 offers and all 12 period/scope result rows. Exposure never overlaps within a one-ES population. All P&L bridges reconcile exactly.
- Original source files and all 41 raw-file hashes were verified before and after execution. Original packages, outputs, DR1/SB1 and database/service state were not written to.
- The small offline generation completed in under six seconds; the separate scalar verification completed in about three seconds on this run. These are research timings, not production latency claims.
- Only new research scripts/data and this report were created. No application code, Development startup, financial lifecycle, commit, push or deployment occurred.

## Evidence and reproducibility

New isolated research output: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/morning-bear-fixed-entry-loss2000-v1/`.

`protocol.json` pins the exact inputs, accounting and generation script. `all-candidate-paths.json`, `paired-candidates.json`, `morning-bear-accepted.json`, `portfolio-accepted.json`, `portfolio-capacity.json`, `results.json`, `pnl-bridges.json`, `execution-receipt.json`, and `independent-verification.json` retain the full comparison and evidence. Monetary values are exact decimal strings; Sharpe uses labeled floating arithmetic.

The research-only scripts are `run.py` and `verify.py`. They refuse to overwrite their outputs. To repeat, copy only the two scripts into a fresh sibling directory under the same `.artifacts` root, then invoke `python <new-directory>/run.py` followed by `python <new-directory>/verify.py`. Retain the original result directory. No package build, Docker, PostgreSQL/NATS or market-data service is required.
