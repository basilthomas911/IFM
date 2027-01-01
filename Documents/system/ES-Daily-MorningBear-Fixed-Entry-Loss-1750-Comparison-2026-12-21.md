# Morning Bear fixed $1,750 versus fixed $2,000 and DD2000

Date: 2026-12-21. Completed offline research comparison; no replacement application rule selected.

## Finding

Fixed $1,750 earns $103.52 more over both raw-tick years than fixed $2,000, with smaller maximum drawdown and smaller worst realized losses. It still earns $658.00 less than DD2000. The older and newer years respond differently. Both fixed limits preserve the original no-stop recovering winners, but different exit times change subsequent capacity and the final trade count.

The original DD2000 baseline and the completed fixed-$2,000 study remain unchanged. No application code changed; only new isolated research scripts, data and this report were added. Development and financial lifecycle tests remain stopped; DR1/SB1 remain preserved. Implementation acceptance remains 13/20 (65%).

## Controlled comparison

The new candidate uses the same 83 original Morning Bear potential entries and original raw prices, contract mapping, entry-time ATR eligibility, next-original-record entry fills, native extension/session-cutoff endpoints and original fees/slippage. It does not regenerate signals or change strategy eligibility.

Fixed $1,750 exits at the first actual raw observation where open marked P&L is <=-$1,750 relative to the original entry anchor, which never ratchets. All trailing stops are disabled for the fixed-loss candidate. Native extension and session-cutoff exits remain; risk has priority on a same-row tie. DD2000 remains the original peak-marked-P&L drawdown rule.

Accounting matches both prior studies exactly: short gross P&L is (entry-current price)*$50, open mark subtracts half the original $29.50/$29.48 round-trip cost, and final net subtracts full costs. The original observed-row exit-price convention is retained. Hence the fixed $1,750 trigger can produce a **$1,767.00** realized loss after tick crossing and remaining closing costs, just as the fixed $2,000 trigger produced $2,017.00. These triggers do not guarantee exact realized-loss ceilings. No extra slippage or changed fill convention was introduced.

Morning Bear-only one-contract capacity and combined global-one-ES capacity across the same 438 original offers are independently recalculated. The $2,000 study is reused from its pinned, independently verified outputs rather than overwritten or silently rerun. Input pins match exactly between studies. The original 428-trade DD2000 portfolio is reproduced unchanged.

## Morning Bear results by period

| Period | Policy | Trades | Wins / losses | Win rate | Net profit | Maximum drawdown | Worst trade |
|---|---|---:|---:|---:|---:|---:|---:|
| Dec 2024-Nov 2025 | DD2000 trailing | 36 | 31 / 5 | 86.11% | $10,775.50 | $3,535.00 | -$1,804.50 |
| Dec 2024-Nov 2025 | Fixed $2,000 | 34 | 30 / 4 | 88.24% | $11,397.00 | $3,338.50 | -$2,017.00 |
| Dec 2024-Nov 2025 | Fixed $1,750 | 35 | 31 / 4 | 88.57% | $11,005.00 | $3,747.50 | -$1,767.00 |
| Dec 2025-Nov 2026 | DD2000 trailing | 37 | 30 / 7 | 81.08% | $4,583.88 | $4,031.36 | -$1,829.50 |
| Dec 2025-Nov 2026 | Fixed $2,000 | 36 | 29 / 7 | 80.56% | $3,200.86 | $4,868.86 | -$2,017.00 |
| Dec 2025-Nov 2026 | Fixed $1,750 | 37 | 30 / 7 | 81.08% | $3,696.38 | $4,118.86 | -$1,767.00 |
| Full two years | DD2000 trailing | 73 | 61 / 12 | 83.56% | $15,359.38 | $4,031.36 | -$1,829.50 |
| Full two years | Fixed $2,000 | 70 | 59 / 11 | 84.29% | $14,597.86 | $4,868.86 | -$2,017.00 |
| Full two years | Fixed $1,750 | 72 | 61 / 11 | 84.72% | $14,701.38 | $4,118.86 | -$1,767.00 |

The $1,750 rule versus fixed $2,000 earns $392.00 less in the older year and $495.52 more in the newer year. Morning Bear drawdown increases by $409.00 in the older year but falls by $750.00 in the newer year and the full two-year curve. It is not an improvement in every period/metric.

Versus DD2000, fixed $1,750 earns $229.50 more in the older year and $887.50 less in the newer year. Its full-period Morning Bear drawdown is $87.50 larger.

## Recalculated combined four-strategy results

| Period | Policy | Trades | Net profit | Maximum drawdown |
|---|---|---:|---:|---:|
| Dec 2024-Nov 2025 | DD2000 trailing | 189 | $17,237.00 | $6,785.50 |
| Dec 2024-Nov 2025 | Fixed $2,000 | 187 | $17,858.50 | $6,998.00 |
| Dec 2024-Nov 2025 | Fixed $1,750 | 188 | $17,466.50 | $6,748.00 |
| Dec 2025-Nov 2026 | DD2000 trailing | 239 | $21,714.06 | $3,666.26 |
| Dec 2025-Nov 2026 | Fixed $2,000 | 238 | $20,331.04 | $4,503.76 |
| Dec 2025-Nov 2026 | Fixed $1,750 | 239 | $20,826.56 | $3,753.76 |
| Full two years | DD2000 trailing | 428 | $38,951.06 | $6,785.50 |
| Full two years | Fixed $2,000 | 425 | $38,189.54 | $6,998.00 |
| Full two years | Fixed $1,750 | 427 | $38,293.06 | $6,748.00 |

Fixed $1,750's combined two-year drawdown is $37.50 smaller than DD2000's, while newer-year drawdown is $87.50 larger. Morning Bear drawdown and combined portfolio drawdown are different curves and must not be substituted for each other. The other three strategies retain identical accepted trades and P&L in these particular comparisons.

## Full-period Morning Bear trade quality

| Metric | DD2000 | Fixed $2,000 | Fixed $1,750 |
|---|---:|---:|---:|
| Average winner | $559.64 | $563.94 | $559.64 |
| Average loser | -$1,564.91 | -$1,697.67 | -$1,766.99 |
| Expectancy per trade | $210.40 | $208.54 | $204.19 |
| Profit factor | 1.8179 | 1.7817 | 1.7564 |
| Largest winner | $1,395.50 | $1,395.50 | $1,395.50 |
| Largest loser | -$1,829.50 | -$2,017.00 | -$1,767.00 |
| Closed-trade maximum drawdown | $3,231.36 | $4,068.86 | $3,528.76 |
| Annualized realized-P&L Sharpe proxy | 1.5762 | 1.3857 | 1.4696 |

Profit factor and winner/loser sums use net trade P&L after modeled costs. Drawdown uses the original intratrade-extrema method; closed-trade drawdown is separate. Sharpe retains the original realized-session-P&L proxy, with all 482 comparable sessions, zero-trade dates included and sqrt(252) annualization. It is not a full marked-equity-return Sharpe. Seventeen legacy-excluded sessions remain excluded.

## Recovery and capacity explanation

The fixed $1,750 cap preserves all 71 profitable untruncated candidate paths at their original natural exits, including all 56 originally accepted no-stop winners. No original winning recovery is stopped by this threshold in the inspected sample. This is a descriptive full-sample result, not a guarantee for unseen trades.

Relative to DD2000, fixed $1,750 loses $175.00 on changed exits among common accepted entries. It also blocks April 11, 2025 SignalRow348713, a later $483.00 winning entry, while allowing the earlier position to recover. The exact total difference is **-$175.00 - $483.00 = -$658.00**. This reconciles for Morning Bear and the combined portfolio.

Relative to fixed $2,000, the $1,750 candidate loses $762.50 on shared entries but frees capacity for two more winning entries: April 10, 2025 SignalRow431289 (+$370.50), and November 25, 2026 SignalRow407879 (+$495.52). Thus **-$762.50 + $866.02 = +$103.52**. The improvement comes from capacity, not uniformly better outcomes on the same entries.

April 11's original early trade still recovers from DD2000's -$642.00 outcome to +$483.00 under both fixed limits. Conversely, some originally losing paths recover part of their losses without ever becoming winners; tightening the entry cap can prevent those partial recoveries. Candidate and accepted trade populations must remain separate in the paired reports.

## Verification, scope and preservation

The new generation reproduces all 83 DD2000 paths and the exact baseline 428-trade portfolio before comparing. A separate verifier uses a constant entry-anchored **price boundary** to independently check all 83 fixed-$1,750 first crossings, unchanged entry/cost fields, exit rows/prices/timestamps and P&L/extrema. It verifies global capacity across all 438 offers and all 12 new scope/period result rows. The combined three-way report verifies 18 rows by linking the prior independently verified fixed-$2,000 results and confirming identical source pins and DD2000 summaries.

The original input/raw-file hashes remain unchanged. All 17 files from the completed $2,000 study were hashed before the new work and rechecked unchanged afterward. No original results, frozen package/source/configuration, services or databases were modified. DR1/SB1 were not written to. No Development startup, financial lifecycle, application code change, commit, push or deployment occurred.

Only the requested $1,750 fixed threshold was added. There was no parameter sweep, no new entry filter, no model fitting and no automatic rule adoption. Both years were previously inspected; additional threshold comparisons on them are exploratory. The original baseline remains selected.

## Evidence and repeatability

New isolated output: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/morning-bear-fixed-entry-loss1750-v1/`.

Read `protocol.json`, `all-candidate-paths.json`, `paired-candidates.json`, `morning-bear-accepted.json`, `portfolio-accepted.json`, `portfolio-capacity.json`, `results.json`, `pnl-bridges.json`, `1750-vs-2000-pnl-bridges.json`, `three-way-results.json`, `three-way-results.csv`, `independent-verification.json`, `three-way-verification.json` and `prior-study-preservation.json`. Monetary JSON values are exact decimal strings; Sharpe is labeled floating arithmetic.

`run.py` and `verify.py` are small research-only scripts, copied into this new directory with only the fixed budget/labels changed; their DD2000 reference is unchanged. They refuse to overwrite outputs. A repeat requires a fresh sibling output directory containing only those scripts, followed by `python <fresh-directory>/run.py` and `python <fresh-directory>/verify.py`. No application package build or database/market-feed startup is required.
