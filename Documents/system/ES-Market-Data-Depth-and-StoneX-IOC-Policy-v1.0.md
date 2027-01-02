# ES market-data depth and future StoneX IOC execution

Revision: 1.0. Status: selected data policy; future executor design remains deferred.

Research execution companion: [selected IOC policy revision 1.0](StoneX-Selected-Research-IOC-Execution-Policy-v1.0.md) records the adopted 30-second entry window, 20-contract clips, full usable displayed-size participation, 150–750 ms replenishment jitter centered near 300 ms and one-point adverse bound. It retains MBP-1 and does not change the application or authorize a live executor. The qualified research replenishment proxy and its quote-coverage limitations are explicit in that companion.

## Selected scope

Keep CME GLBX.MDP3 ES raw trades and event-driven MBP-1 quotes. Do not upgrade to live MBP-10 now. Retain definitions, statistics, history/indicator seeds and ES rollover. This documentation changes neither application code nor subscriptions. Development remains stopped and IN04 remains deferred. DR1/SB1/V33/V8/R24 and research baselines remain preserved.

The four selected ES strategies use trade-derived ITI waves, price milestones, EMA, ATR and their configured entry/exit rules. They do not require ten-level order-book depth. MBP-1 supplies best bid/ask prices and displayed quantities for spread checks and executable-price selection. It does not replace required trade history, calibration or reference data.

## Minimum future IOC multi-clip design

MBP-1 can support a best-price executor that submits bounded, marketable IOC clips using a fresh best bid/ask and conservative participation in displayed quantity. A single position intent may produce multiple child clips; aggregate pending and filled exposure must stay within the approved quantity and cached margin budget. Process broker acceptance, partial fills, canceled remainders and ambiguous outcomes before reusing reserved quantity or capital. Independent reductions and exits take priority over new entry clips.

An IOC order's unfilled remainder cancels immediately; it is different from the current candidate's single marketable limit with a two-second expiry. Confirm StoneX API IOC semantics before implementation. Neither MBP-1 nor MBP-10 guarantees fills: displayed liquidity can change before arrival. Do not assume an entire parent order fills at the observed best price or that repeated clips have zero market impact.

## When MBP-10 would be needed

Require depth from a qualified source when the executor must use quantities beyond the best bid/ask to:

- Estimate cumulative executable quantity or average price across several levels within an approved slippage bound.
- Choose a marketable limit that intentionally crosses more than the best level.
- Make clip-size or pacing decisions from multi-level liquidity, replenishment or depth imbalance.
- Qualify historical simulations of those depth-dependent execution decisions.

A larger parent position alone does not automatically require MBP-10 if execution remains at the best price with smaller clips. Conversely, even a small order can exceed available top-level liquidity. Judge the requirement from clip behavior and measured execution quality, not a fixed contract-count threshold.

MBP-10 aggregates ten price levels per side. It cannot establish exact individual-order queue position or liquidity beyond those levels. A future passive queue-based design may require MBO; that is outside the selected IOC scope.

## Qualification before paying for depth

First measure MBP-1-based clip fill/partial-fill rates, unfilled remainders, parent completion time, realized slippage, quote age and execution failures. Reconsider depth if the executor repeatedly encounters inadequate best-price liquidity or needs deeper prices to meet its execution bounds. Set acceptance thresholds in the future executor design rather than inventing them here.

Confirm whether StoneX's execution connection can supply suitable ES depth, its licensing/fees, timestamps and contract mapping before buying a second depth feed. Databento and broker observations are not automatically simultaneous; broker acknowledgments and fills remain authoritative for execution state. Qualify feed freshness and clock alignment, with market data cached in memory and measurements kept off the strategy hot path.

Use a bounded historical depth study to show whether deeper-book decisions improve execution costs enough to justify recurring fees and additional processing. Preserve strategy entries and baseline assumptions during the comparison. Historical depth access is separate from live entitlement.

## Account findings and references

The account inspection found CME Standard active at US$199/month, with live trades and MBP-1 included. Live MBP-10 was excluded; CME Plus listed US$1,750/month plus license fees and an annual contract, a US$1,551/month base increase. Standard listed the latest month of historical MBP-10; older history may incur usage charges. These are observed portal terms, not a permanent quote or authorization to upgrade. Recheck account-specific terms before any purchase.

Sources: [Databento schema definitions](https://databento.com/docs/schemas), [MBP-1](https://databento.com/docs/schemas/mbp-1), [MBP-10](https://databento.com/docs/schemas/mbp-10), [CME MBP versus MBO](https://www.cmegroup.com/articles/faqs/market-by-order-mbo.html), and [account CME plan](https://databento.com/portal/live-data/plans/cme).
