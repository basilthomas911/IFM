# Afternoon Bull Fade — basic application profit qualification

Status: **Passed — one controlled profitable full financial lifecycle in isolated V32.** The separate [Afternoon Bull Fade loss lifecycle](ES-Daily-AfternoonBullFade-Loss-Application-Qualification-v1.md) now also passes in V33. B5 profit expansion is 3/3 complete. The original profit evidence below retains its V32 scope; this is not a same-build matrix claim. Development remains stopped, and DR1/SB1, previous packages, research baselines and failed-attempt evidence are preserved.

## Actual financial result

| Item | Observed |
|---|---|
| Case | Afternoon Bull Fade profit, controlled 4 November 2026 ES20261218 session |
| Initial state | Fresh account, $100,000 cash, no position |
| Opening | Sell one at **6010.25** |
| Closing | Buy one at **6005.00** |
| Exit reason | `PLAN.ES_DAILY.PRICE_TARGET` |
| Gross / fees / net | **$262.50 / $2.00 / $260.50** |
| Final cash / position | **$100,260.50 / flat**, financial revision 10 |
| Owned invocation phase | **289.98 seconds** after package validation, including preparation, execution, preservation and shutdown; excludes the final frozen-baseline scan |

The case reuses prepared history and starts with fresh trading state. It runs the same C# workflow, risk, single actor, emulator and protection code as the selected candidate. It is explicitly `SyntheticControlled`; it is not a replayed trade from the two-year research corpus. Its declared $2 emulator fees differ from the research cost model. The independent expected result is not available to the trading runtime.

The genuine source entry crossing is trade 1833, followed by executable quote 1834 at bid 6010.25. The first post-entry target touch is trade 1894, followed by executable quote 1895 at ask 6005. Native trade/journal ordinals exclude quote-only records; use the source-chronology receipt when comparing those ordinals. All 1,954 original source records were acknowledged.

## Normal strategy inputs and protection

The original unversioned afternoon policy remains unchanged: locked threshold 10, initial full-threshold short stop **6020.25**, logical midpoint **6005.125**, executable quarter-point target **6005.00**. Read-only normal-code reconstruction confirms the carried stop follows favorable extremes: 6020.00 at price 6010 and 6015.00 at the target. The position closes on its midpoint target before that stop is hit. These are reconstructed normal-monitor states from committed inputs and observations, not individually persisted stop records.

The committed snapshot contains all 1,800 seconds of current pressure coverage and five original prior-session feature sets. The normal failure-conditioned assessment returns `Keep=true / BaselineOutsideFailureState`; this is a valid business branch with complete inputs, not a missing-history fallback. This case does not claim to exercise the conditional failure-state efficiency rejection branch. Prior-history provenance remains `PinnedRawAndExtractedSourceFeatures.NotEventStoreReceipt.v1`; no event-store receipt is invented.

## Financial durability and retirement

The actual Risk Manager decision retains **$50,000 allocation eligibility per contract**, quantity one, the explicit case-specific $2,500 loss cap and a calculated loss charge of $527. Separate broker settlement funding is **$26,001**: $25,000 margin + $1,000 variation reserve + $1 fee reserve. The allocation rule does not mean $50,000 was reserved.

The normal lifecycle records two filled orders, two executions, two fees and two balanced durable trade postings, ending flat at financial revision 10 with no pending obligations or unconfirmed broker writes. Financial writers joined and broker ownership was released. Normal retirement removed the private runtime database/principal and revoked its NATS access after preserving the originals. All nine normal preservation artifacts match their pins; the full original PostgreSQL archive was decoded successfully. The normal full database JSON export is 413,538,078 bytes, within the corrected bound.

The original parent, child, native worker, private PostgreSQL and private NATS process instances are absent. Private ports 16432/15222 are free, and the five explicitly protected older process instances retain their original start times, paths and hashes. No development environment was started.

Final read-only verification matches all 40,797 original DR1/SB1 source/package entries and eight configuration receipts, with no errors or writes to the originals. The final verifier exited successfully; the earlier before-run and intermediate preservation receipts remain retained.

Two startup broker-observation attempts were refused before account snapshot admission. The original error records remain preserved. Later normal readiness qualification confirms the fresh $100,000 account, zero orders/fills and financial revision 7 before entry; the final lifecycle succeeds. This is not a claim of error-free startup, and the exact first accepted callback timestamp is not retained.

## Harness corrections and preserved attempts

The first attempt exposed a fixture validator hardcoded to Morning Bull's 1406/1407 preparation/action ordinals. A candidate-only composition fix accepts a positive bounded prefix and its contiguous first action; this afternoon case requires 1832/1833. Identity, closed-false readiness and source bounds remain enforced. Twenty-five focused checks passed.

The next attempt completed the normal financial lifecycle but failed afterward while exporting database evidence: aggregate raw rows were 408,777,536 bytes, above the old 256 MiB allowance. Its final account was independently verified flat, retired and reconciled. The complete original database archive, decoded contents and stable original files were preserved before stopping its private infrastructure; no financial replay, reclose, reset, database drop or deletion occurred. That original invocation remains recorded as failed.

V32 changes only the parent infrastructure DLL/PDB relative to V31. Aggregate export and matching final-read limits become **512 MiB**; individual row (4 MiB), total row count (32,768), table count (512), access, identity and writer-join guards remain unchanged. Eleven focused boundary checks passed. The exact normal serialized export measures 413,538,049 bytes; a read-only component export completed in 10.25 seconds under the unchanged 30-second cleanup allowance. Financial and strategy binaries, source, case, oracle and runtime budgets are unchanged.

## Evidence

- [Actual independent lifecycle assertions](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/independent-lifecycle-assertions.json)
- [Actual financial readback](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/runtime/preserved/35c294255ecf4001abab049bb29fa6b4/actual-financial-readback.json)
- [Independent source and fill chronology](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/independent-actual-source-fill-chronology-v2.json)
- [Normal-code protection reconstruction](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/readonly-afternoon-bull-fade-stop-reconstruction-v1.md)
- [Actual process quiescence](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/root-quiescence-v1.json)
- [Independent financial durability review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/independent-fade-financial-durability-peer-v1.json)
- [Independent final review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/independent-final-fade-peer-v2.json)
- [Final DR1/SB1 verification](D:/IFM/Backtesting/B3-Control/b5-afternoon-bull-fade-profit-control-v1/dr1-sb1-after.json)
- [Export correction and preservation disposition](D:/IFM/Backtesting/B3-Control/b5-afternoon-bull-fade-profit-control-v1/finalization-export-disposition.md)

This qualifies one candidate application case. It does not complete B5, the loss matrix, full SP13, development deployment or production qualification. Overall implementation acceptance remains **13/20 work packages (65%)**.
