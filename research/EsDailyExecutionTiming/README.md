# Four-strategy ES execution-timing comparison

Offline research over the same December 2024–November 2026 raw-trade inputs as the saved four-strategy portfolio. No broker, provider, application replay controller or database connection is used.

## Comparison design

Keep the detector, monthly guard calibration, H2 decisions, morning-bearish ATR gate, entry opportunities, costs and one-contract sizing unchanged. Use **all 438 pre-capacity opportunities**, including opportunities blocked in the original 428-trade portfolio. Read each of the 499 original raw input files, verify ordering and checksums where the manifest supplies them, and recompute trade outcomes from raw prices.

The zero-delay control must reproduce all 428 saved accepted trades field by field, including entry/exit rows and timestamps, prices, exits, P&L, local marked drawdown, and the published annual portfolio metrics. Baseline mismatch is a failure, not an acceptable tolerance.

Prespecified timing scenarios:

- Saved convention: next-record entry, trigger-record exit.
- 50, 100, 250, 500 and 1,000 milliseconds per entry/exit leg.
- 6,000 and 10,500 milliseconds per leg as slow-path stress cases. Earlier C# measurements concerned opening-order acceptance; these symmetric scenarios are not measurements of closing latency.
- Reproducible variable latency: assumed lognormal p50 100 ms / p95 250 ms, bounded 10–1,000 ms. Independent entry/exit samples derive from the opportunity identity. This distribution is not fitted to P&L or calibrated from IBKR.

Delay is an assumed total signal/event-to-entry-fill or exit-trigger-to-closing-fill interval. It is not an independently measured broker round trip.

## Execution mechanics

An opening fills at the first original trade at or after its simulated arrival, always later in sequence than the signal. Its stop starts from that simulated actual opening fill. Afternoon bearish's target is rebased to fill minus 7.5 points; the afternoon bullish fade keeps its original DC/extension midpoint. Morning native exits use subsequent matching native events, not a projected arithmetic threshold. Morning bearish retains the existing research marked-P&L convention, including half of the modeled round-trip charge before the $2,000 drawdown test.

Once a close is triggered, it stays latched. Its execution occurs after its own delay, even if price reverses in the meantime. Marked P&L includes the interval until that closing fill. Shared capacity remains occupied through both opening and closing in-flight intervals; all opportunities are re-arbitrated chronologically. There is no same-wave retry and no additional financial-settlement delay after a simulated closing fill.

An already in-flight opening is not given a hindsight-perfect cancellation because price moved through its target. It fills and requests protection if its price-target geometry or entry window has expired. The existing morning-bearish policy has no arithmetic profit target. This matches the actual-fill/protection distinction rather than pretending that every late order simply disappeared without a fill.

The existing $29.50 / $29.48 research round-trip charge already includes its modeled fees and slippage. It is retained once; the same slippage is not also added to raw execution prices.

## Interpretation limits

Raw trade prints are **execution proxies**. They do not prove that our order could fill at that price or reconstruct historical bid/ask, order priority, liquidity depth, partial fills or limit-order behavior. Fixed and variable delays are estimated scenarios. There is no measured IBKR latency distribution, volatility-dependent routing model or full application fund/risk workflow in this isolated research comparison.

These results measure sensitivity to elapsed execution time. They do not establish live executable P&L or replace the separate end-to-end application qualification.

## Running

Use Python with NumPy installed, from the repository root:

```powershell
python -m unittest discover -s research/EsDailyExecutionTiming -p "test_*.py" -v
python research/EsDailyExecutionTiming/compare.py --output .test-results/es-execution-timing-new-run
```

Original local research inputs and saved reference artifacts must be available. Use a new output directory; the comparison will not overwrite an existing completed result.

Outputs include the frozen protocol, input hashes and exact-baseline verification, annual/monthly metrics, per-strategy attribution, per-leg observed timings, accepted trades, shared-capacity decisions and trade-by-trade changes against the baseline.
