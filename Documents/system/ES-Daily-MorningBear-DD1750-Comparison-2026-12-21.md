# Morning Bear DD1750 versus DD2000 and fixed $1,750

Date: 2026-12-21. Completed offline raw-tick research comparison; no application rule adopted.

## Finding

In this historical comparison, DD1750 improves net profit and reduces maximum drawdown against both DD2000 and fixed $1,750 in each raw-tick year and over both years together, for Morning Bear and the combined four-strategy portfolio.

Against DD2000 it accepts exactly the same 73 Morning Bear trades, preserves all 61 winning trades unchanged, and reduces each of the 12 losses by exactly $250. Thus the net improvement is **$3,000**, without any added/removed accepted trade. All 428 combined-portfolio trade identities are also unchanged. DD2000 remains preserved as the reference; no application code or deployed parameter changed.

## Rules, data and execution held fixed

The same 83 original potential Morning Bear entries, original next-record entry fills, contract mapping, entry eligibility, prices and original modeled costs are reused. No indicator, signal or entry is regenerated or refitted. The original native extension and session-cutoff endpoints are reused from the verified untruncated paths; the native detector is not rerun. The original observed-record close-price model and stop priority on a same-row extension/cutoff tie are retained.

- **DD2000:** original first crossing where peak marked P&L (initialized at zero) minus current open mark >=$2,000.
- **DD1750:** identical peak-marked-P&L rule, with only the budget changed to $1,750. For one ES this is a **35-point trailing giveback**, with the original cost-adjusted initial boundary.
- **Fixed $1,750:** first crossing of -$1,750 open marked P&L relative to entry, with no trailing or profit ratchet; reuse the completed pinned comparison unchanged.

The cash convention is unchanged: open mark subtracts half of the original $29.50/$29.48 round-trip modeled costs in integer cents; full costs apply to the close. Peak starts at zero. Consequently DD1750 is exactly the cash-budget counterpart of DD2000, rather than a separately modified initial price-stop model. Once a favorable cost-adjusted peak is established, it follows the lowest post-entry price at35 points. Before that, the cost-adjusted zero-peak boundary can differ slightly from a fee-free35-point price trail. Exit thresholds are not guaranteed realized-loss limits; gaps and closing costs remain part of the original model.

Capacity is recomputed independently for Morning Bear-only one ES and for global one-ES capacity across the same 438 original offers. Original source-row ordering, same-row exit/entry handling, simultaneous-conflict rejection and no queue/reentry semantics remain unchanged. Other strategies retain their original inputs and exit rules.

## Morning Bear: net profit and drawdown

| Period | Policy | Trades | Wins / losses | Net profit | Maximum drawdown | Worst trade |
|---|---|---:|---:|---:|---:|---:|
| Dec 2024-Nov 2025 | DD2000:40-point-equivalent trail | 36 | 31 / 5 | $10,775.50 | $3,535.00 | -$1,804.50 |
| Dec 2024-Nov 2025 | DD1750:35-point-equivalent trail | 36 | 31 / 5 | $12,025.50 | $3,035.00 | -$1,554.50 |
| Dec 2024-Nov 2025 | Fixed $1,750 entry loss | 35 | 31 / 4 | $11,005.00 | $3,747.50 | -$1,767.00 |
| Dec 2025-Nov 2026 | DD2000:40-point-equivalent trail | 37 | 30 / 7 | $4,583.88 | $4,031.36 | -$1,829.50 |
| Dec 2025-Nov 2026 | DD1750:35-point-equivalent trail | 37 | 30 / 7 | $6,333.88 | $3,281.36 | -$1,579.50 |
| Dec 2025-Nov 2026 | Fixed $1,750 entry loss | 37 | 30 / 7 | $3,696.38 | $4,118.86 | -$1,767.00 |
| Full two years | DD2000:40-point-equivalent trail | 73 | 61 / 12 | $15,359.38 | $4,031.36 | -$1,829.50 |
| Full two years | DD1750:35-point-equivalent trail | 73 | 61 / 12 | $18,359.38 | $3,281.36 | -$1,579.50 |
| Full two years | Fixed $1,750 entry loss | 72 | 61 / 11 | $14,701.38 | $4,118.86 | -$1,767.00 |

DD1750 adds $1,250 in the older year and $1,750 in the newer year versus DD2000. These correspond to five and seven loss exits improved by $250. Morning Bear maximum drawdown falls by $500 in the older year, $750 in the newer year, and $750 over the two-year curve.

Against fixed $1,750, DD1750 adds $1,020.50 in the older year and $2,637.50 in the newer year, totaling $3,658.00.

## Combined four-strategy portfolio

| Period | Policy | Trades | Net profit | Maximum drawdown |
|---|---|---:|---:|---:|
| Dec 2024-Nov 2025 | DD2000:40-point-equivalent trail | 189 | $17,237.00 | $6,785.50 |
| Dec 2024-Nov 2025 | DD1750:35-point-equivalent trail | 189 | $18,487.00 | $6,535.50 |
| Dec 2024-Nov 2025 | Fixed $1,750 entry loss | 188 | $17,466.50 | $6,748.00 |
| Dec 2025-Nov 2026 | DD2000:40-point-equivalent trail | 239 | $21,714.06 | $3,666.26 |
| Dec 2025-Nov 2026 | DD1750:35-point-equivalent trail | 239 | $23,464.06 | $2,916.26 |
| Dec 2025-Nov 2026 | Fixed $1,750 entry loss | 239 | $20,826.56 | $3,753.76 |
| Full two years | DD2000:40-point-equivalent trail | 428 | $38,951.06 | $6,785.50 |
| Full two years | DD1750:35-point-equivalent trail | 428 | $41,951.06 | $6,535.50 |
| Full two years | Fixed $1,750 entry loss | 427 | $38,293.06 | $6,748.00 |

The other three strategies' accepted trades and outcomes remain unchanged. The aggregate DD1750 uplift is entirely the twelve Morning Bear exit improvements. Combined full-period drawdown falls only $250 versus DD2000, even though Morning Bear's own drawdown falls $750: these are different chronological equity curves, not additive drawdowns.

## Full-period Morning Bear statistics

| Metric | DD2000 | DD1750 | Fixed $1,750 |
|---|---:|---:|---:|
| Win rate | 83.56% | 83.56% | 84.72% |
| Average winner | $559.64 | $559.64 | $559.64 |
| Average loser | -$1,564.91 | -$1,314.91 | -$1,766.99 |
| Expectancy per trade | $210.40 | $251.50 | $204.19 |
| Profit factor | 1.8179 | 2.1635 | 1.7564 |
| Largest winner | $1,395.50 | $1,395.50 | $1,395.50 |
| Largest loser | -$1,829.50 | -$1,579.50 | -$1,767.00 |
| Closed-trade maximum drawdown | $3,231.36 | $2,481.36 | $3,528.76 |
| Annualized realized-P&L Sharpe proxy | 1.5762 | 1.9750 | 1.4696 |

Profit factor and winner/loser metrics use net trade P&L after modeled costs. Maximum drawdown uses the original recorded-intratrade-extrema method; closed-trade drawdown is separate. Sharpe remains the labeled realized-session-P&L proxy across482 comparable sessions, including zero-trade days with sqrt(252) annualization. It is not a reconstructed marked-equity-return Sharpe. The17 legacy-excluded dates remain separate and excluded.

## Recoveries and capacity

DD1750 preserves every DD2000 winner and introduces no additional stopped no-stop winner compared with DD2000. It does **not** preserve every no-stop recovery: April11,2025, SignalRow304830 still stops, at -$392.00 rather than DD2000's -$642.00; without a stop that same candidate ultimately closes +$483.00. The fixed $1,750 limit permits that recovery but holds the position long enough to block the later April11 SignalRow348713 winner worth $483.00.

Relative to fixed $1,750, DD1750 gains $3,175.00 from changed exits on shared accepted entries and $483.00 from that additional entry, reconciling exactly to **$3,658.00**. Against DD2000 there are no capacity additions or removals: the full $3,000 improvement comes from changed exits alone. Row-level bridge files record both scopes and every period.

Of the original56 accepted no-stop winners, both trailing variants preserve55 at their original exits; the same April11 path is the one exception. The fixed limit preserves all56. These recovery populations must not be confused with each variant's final accepted win count after capacity changes.

## Verification and preservation

- Reproduced all83 original DD2000 candidate paths, original Morning Bear capacity, and the exact428-trade combined reference before comparison.
- Independently verified all83 DD1750 paths using a lowest-price watermark and35-point rebound boundary, with the original initial-cost adjustment. This is a separate expression from the cash-peak predicate used to generate the candidate. First-crossing rows, exit prices/timestamps, drawdown trigger values, extrema and P&L match.
- Independently verified all438 offers' global capacity and12 candidate/reference scope-period result rows. The three-way comparison reuses six fixed-$1,750 result rows with identical original input pins, for18 reported rows.
- Explicitly verified identical accepted trade identities against DD2000, unchanged61 Morning Bear /279 combined winners, and twelve losses improved by exactly $250. All exit/capacity P&L bridges reconcile.
- Original data/raw-input hashes remain unchanged. All38 files in the completed fixed-$1,750 and fixed-$2,000 studies were pinned before this work and rehashed unchanged after it. Neither prior study nor the baseline was rewritten.
- Only the requested DD1750 variant was executed. No parameter sweep, extra filter, fitting, application code change, Development startup, financial lifecycle, database/service mutation, commit, push or deployment occurred. DR1/SB1 were not written to.

These are exploratory results from years already inspected and multiple exit comparisons already performed. The observed improvement does not prove future performance or a stable optimum. No rule or parameter was automatically promoted into the application. Implementation acceptance remains13/20 (65%); Development and financial lifecycle tests remain stopped.

## Evidence and repeatability

New isolated research output: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/morning-bear-dd1750-v1/`.

`protocol.json` pins inputs, generation script, rule and accounting. Read `all-candidate-paths.json`, `paired-candidates.json`, `morning-bear-accepted.json`, `portfolio-accepted.json`, `portfolio-capacity.json`, `three-way-results.json`, `three-way-results.csv`, `pnl-bridges.json`, `dd1750-vs-fixed1750-bridges.json`, `independent-verification.json`, `three-way-verification.json` and `prior-studies-preservation.json`. Monetary JSON values are exact decimal strings; Sharpe uses labeled floating arithmetic.

The small research-only scripts are `run.py` and `verify.py`; neither imports the application or starts infrastructure. They refuse to overwrite results. Repetition requires copying only those two scripts into a fresh sibling directory beneath the same `.artifacts` root, then invoking `python <fresh-directory>/run.py` and `python <fresh-directory>/verify.py`. Preserve the original result directory.
