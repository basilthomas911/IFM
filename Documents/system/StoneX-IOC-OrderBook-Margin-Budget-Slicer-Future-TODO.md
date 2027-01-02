# StoneX IOC order-book slicer — future TODO

Status: future design only; no slicer, IOC execution or research-policy change is implemented by this task.

Subsequent research adoption is recorded separately in the [selected research IOC policy revision 1.0](StoneX-Selected-Research-IOC-Execution-Policy-v1.0.md): 30-second entry retry window, 20-contract clips, full usable best-size participation, 150–750 ms replenishment jitter centered near 300 ms and the fixed one-point adverse bound. That selection updates research only; the application and future live executor remain unchanged. References below to two seconds describe the earlier application/future-design context, not the newly selected research execution policy.

The current isolated C# candidate uses ordinary two-second limit orders at the captured natural price (ask for buys, bid for sells), selected by explicit published `EsDailyExecutionAuthoring:MidpointToNaturalFraction=1.0`. A marketable limit does not guarantee a fill and must not execute beyond its approved price. Unconfigured publications retain the original 0.50 fraction. Research results and execution assumptions remain separate and unchanged.

Future StoneX execution should design an IOC order-book-aware multi-clip owner. It should size the total position and subsequent additions from one internal available-margin budget, reserve that budget for pending clips, and release or consume it only on confirmed cancellation/fill/account updates. Determine each clip from causally available executable depth and approved price bounds; reconcile partial fills and cancel remainders before another clip can reuse that budget.

Use the same margin budget for proactive reductions as equity falls or margin use rises, giving independent risk reductions and urgent exits priority over additional entry clips. Define stale-book handling, maximum quantity/participation, broker acknowledgements, ambiguous outcomes and reconciliation before implementation. Preserve the existing StoneX paper cap, allocation/buffer policy and cutoff until separately reviewed; no increased broker leverage, live authority or capital-policy assumption is authorized here.

Qualification must distinguish strategy intent from clip orders and fills, verify aggregate pending/open exposure and margin reservations, cover partial fills/rejections/cancel races/drawdowns, and compare execution costs without altering the research baseline. Broker-specific IOC support, institutional terms and margin requirements must be confirmed before live deployment.

Governing references: [core financial principles](IFM-Core-Financial-Principles-v1.md) and [broker capital rules](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md).

## Selected market-data scope

The [Gen1 IOC multi-clip draft](StoneX-IOC-Multi-Clip-Gen1-Design-v0.1.md) records the two-second overall parent deadline, sequential IOC clips, partial-fill accounting and independent urgent exits. Gen1 must use MBP-1. The user-approved entry bound permits up to one ES point of adverse slippage from the initial captured ask/bid; a breach stops new clips and requests closure of any partial position. Do not re-anchor the bound or reuse it to restrict urgent closes.

Keep ES trades and MBP-1 for now; do not purchase live MBP-10 for this TODO. The [ES depth and StoneX IOC policy](ES-Market-Data-Depth-and-StoneX-IOC-Policy-v1.0.md) defines the minimum best-price clipping approach, depth-dependent requirements, execution measurements and broker-feed checks required before an upgrade. Multi-level quantity/price decisions require qualified depth; margin calculations alone do not. No IOC executor implementation or live execution is authorized by this documentation update.
