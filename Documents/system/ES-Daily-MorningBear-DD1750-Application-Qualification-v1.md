# Morning Bear DD1750 — basic application profit qualification

Status: **Passed — one controlled profitable full financial lifecycle in V30.** The separate [Morning Bear DD1750 loss lifecycle](ES-Daily-MorningBear-DD1750-Loss-Application-Qualification-v1.md) now also passes in V33. Both afternoon profit cases have passed, completing B5 profit expansion 3/3. The original profit evidence below retains its V30 scope; this is not a same-build matrix claim. Development remains stopped and DR1/SB1, research baselines, earlier packages and failed-run evidence are preserved.

## Implemented change

The existing normal Contracts6/Domain8/Core15 runtime already supports `MorningBear.PeakMarkedDrawdown1750.PerContract.v1`. The V29 preparation adapter intentionally retained the old published drawdown amount. Root37 adds one candidate adapter change: bind the explicitly selected DD1750 amount while retaining the actual published profile, payload identity and selected configuration binding. The other 76 source files are unchanged; strategy decisions, risk, single actor, emulator and monitoring algorithms are unchanged.

V30 is an isolated copy of the qualified V29 roles with only the Root37 DLL and matching PDB changed in each role. The original V29 package remains untouched. New finite Morning Bear invocation/verifier tooling retains the latest V8 lifecycle/error/cleanup flow and normal profitable-case financial assertions. The tools use new candidate filenames; original wrappers and PostgreSQL helper are unchanged.

The normal published profile retains its legacy `Drawdown2000` name for identity compatibility. Both the selected recipe and the actual committed composed candidate explicitly carry **1750**, the selected exit-policy version and a **35-point** protection distance. The legacy label does not select the old monetary behavior.

## Actual result

| Item | Observed |
|---|---|
| Case | `B5.MorningBear.SelectedDD1750.Profit.v1` |
| Instrument | One ES20261218 contract; controlled 4 November 2026 session |
| Opening | Sell one at **5992.50** |
| Closing | Buy one at **5984.50** |
| Exit | First genuine native downward extension, `PLAN.ES_DAILY.NATIVE_EXTENSION` |
| Gross PnL | **$400.00** |
| Actual emulator fees | **$2.00** |
| Net PnL | **$398.00** |
| Initial / final cash | **$100,000.00 / $100,398.00** |
| Final position | Flat, financial revision 10 |
| Whole isolated invocation | **225.08 seconds**, including preparation, startup, preservation and cleanup |

The declared source independently predicted these prices and costs before execution. No expected trade or PnL was passed into the runtime. The case is explicitly `SyntheticControlled`; it is not a replay of a trade from the two-year research corpus. Its existing $2 emulator fee model is distinct from the research cost model.

The normal five-operator Morning Bear workflow approved the entry. Genuine source trade 1407 supplies the first DC−7.5 crossing; matching quote 1408 supplies bid 5992.50. Trade 1468 supplies the first native downward extension; the closing quote supplies ask 5984.50. These are original source-record ordinals; the native trade/journal ordinal excludes the preceding quote-only record and identifies the extension as 1467. The original source finishes at ordinal 1528 with native acknowledgement 1528 and final EOF frame 1532. Neither fill nor close was injected by the harness.

## Protection and capital proof

Read-only reconstruction uses the normal Core binding and Domain8 monitor with the original committed proposal, actual opening fill/fee and 60 committed post-fill observations. The actual selected monetary limit is **DD1750**, with the original fixed15 signal clock and ATR14=10 qualification. The initial fee-adjusted cash-stop level is **6027.48**; at the profit exit the carried cash-stop is **6019.50**. The native extension closes the position before that protective stop is hit. These are reconstructed normal-code states, not individually persisted stop records.

A separate focused normal-monitor check proves that the selected $1,750 giveback triggers where the unchanged legacy $2,000 policy remains open. This profit case does not claim an actual financial stop-loss lifecycle.

The actual Risk Manager decision preserves **$50,000 allocation eligibility per contract**, one strategy unit, the $25,000 margin input, the explicit case-specific **$2,500 maximum loss cap** and a calculated loss charge of $1,777. Separately, the financial request funds **$26,001** of settlement exposure: $25,000 margin + $1,000 variation reserve + $1 fee reserve. That funding amount is not a claim that $50,000 was reserved. Morning Bull's $1,000 case limit was not changed.

## Financial durability and retirement

Independent review verifies two normal filled orders, two execution facts and two commission facts; committed opening/protection evidence and five operator decisions; two balanced durable trade posting receipts at revisions 8 and 9; final flat reconciliation at revision 10; no pending obligations or unconfirmed broker writes; zero remaining fund-scope usage; normal grant retirement, broker ownership release and writer joins.

All nine preserved original artifacts match their hashes. The full original PostgreSQL archive was retained and decoded successfully. The actual parent, child, native worker, private PostgreSQL and private NATS original process instances are absent, private ports 16432/15222 are free, and the five excluded old test processes are unchanged. DR1/SB1 verification before and after matches all original 40,797 source/package entries and eight configuration receipts.

## Evidence

- [Actual lifecycle assertions](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/independent-lifecycle-assertions.json)
- [Actual financial readback](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/runtime/preserved/87d432e2487242469cc6f15f76d1f74c/actual-financial-readback.json)
- [Normal-code reconstructed protection levels](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/readonly-bear1750-stop-reconstruction-v1.md)
- [Independent financial review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/independent-bear1750-financial-durability-peer-v1.json)
- [Allocation versus financial funding](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/readonly-allocation-versus-funded-capital-v1.json)
- [Independent final review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/independent-final-bear1750-peer-v1.json)

This is a candidate application case qualification, not development deployment, complete B5 acceptance, all-four financial qualification or production certification. Overall implementation acceptance remains **13/20 work packages (65%)**.
