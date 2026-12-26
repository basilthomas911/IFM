# Morning Bear DD1750 — application loss qualification

Status: **Passed — one controlled losing full financial lifecycle in isolated V33.** Morning Bear's profit and loss lifecycles have both passed. Prepared history was reused, trading state was fresh, DR1/SB1 remain unchanged and development remains stopped. Overall accepted work packages remain **13/20 (65%)**; this does not accept the remaining loss/matrix work or whole SP13.

## Actual result

| Item | Observed |
|---|---|
| Case | `B5.MorningBear.SelectedDD1750.Loss.v1` |
| Scope | One SyntheticControlled 4 November 2026 ES20261218 lifecycle |
| Initial account | $100,000 cash, no position |
| Opening | Sell one at **5992.50** |
| Fee-aware DD1750 trigger | **6027.48** |
| Closing | Buy one at **6027.50** |
| Exit reason | `PLAN.ES_DAILY.TRAILING_DRAWDOWN` |
| Gross / fees / net | **−$1,750 / $2 / −$1,752** |
| Final cash / position | **$98,248 / flat**, financial revision 10 |
| Owned invocation phase | **220.77 seconds** after package validation, including preparation, execution, preservation and shutdown |

Root session 43820 exited 0. Normal completion, reconciliation, retirement, joins, independent economic assertions and safe shutdown all passed. This is a controlled application fixture, not a trade replayed from the two-year research corpus. Its declared $2 emulator fee model differs from research costs. Expected results were authored independently before financial execution and are excluded from runtime inputs.

## Source and stop proof

The accepted entry/preparation records and history/calibration values are reused. A new explicitly synthetic loss tail was created without changing the original profit source or old DD2000 generator. Only the new source-hash association was updated in its calibration metadata; history was not regenerated. The original strategy, risk, single actor, emulator and financial algorithms are unchanged.

Actual entry trade 1407 is followed by executable quote 1408. Post-fill prices stay at 5992.50/5992.75 until the first stop-crossing trade 1468 at 6027.50; closing quote 1469 supplies ask 6027.50. All 1528 original records and leases were acknowledged. Native trade/journal ordinals exclude quote-only records.

The committed policy explicitly selects `MorningBear.PeakMarkedDrawdown1750.PerContract.v1`, with a 35-point cash-protection basis. The legacy published profile name still contains Drawdown2000 for identity compatibility; it does not select the monetary amount. The native signal threshold remains 15.

The $1 opening fee makes the unrounded trigger 6027.48. The actual observed quarter-point price/quote crosses at 6027.50, producing marked drawdown $1,751; the second fee leaves realized net loss $1,752. DD1750 is the trigger, not a promise of an exactly $1,750 realized loss. Normal DD2000 remains open at the same observation.

This financial fixture has **no favourable excursion**, so peak marked PnL stays zero. Read-only reconstruction from the committed proposal, actual fill/fee and 60 post-fill observations confirms the normal stop. Separate component evidence verifies favourable-peak ratcheting and distinguishes peak-marked drawdown from fixed entry loss; it is not presented as an additional financial lifecycle.

## Durability and cleanup correction

Independent review verifies all five entry operators, two filled orders/executions/fees, two balanced durable posting batches at revisions 8/9, flat reconciliation at revision 10, no pending obligations or unconfirmed writes, released capacity/broker ownership and joined financial writers. The $50,000-per-contract allocation rule remains distinct from $26,001 broker funding ($25,000 margin + $1,000 variation + $1 fee reserve); the explicit case loss cap remains $2,500.

The first attempt completed the financial close but failed its cleanup resource observation. Its full database archive, decoded contents and stable originals were preserved, then only its exact private services were stopped. Its ledger was not reset, replayed or closed again, and its wrapper remains recorded as failed.

Investigation reproduced a native-worker shutdown observation race; the original diagnostic retained the exception type without its exact stack. V33 corrects that race using a synchronized whole-sample gate and a native-only expected-stop transition **after authentic financial reconciliation**. Parent/PostgreSQL, identity, memory/disk, deadlines and native stop/join checks remain enforced. There is no early global watchdog stop or blanket exception suppression. Changes are confined to the harness invocation module and one additive supervision callback API; business binaries are unchanged. Sixteen focused nonfinancial regressions passed twice, with independent source review.

All nine normal preserved artifacts match their pins. The full database archive (61,702,221 bytes) and decoded contents (201,027,133 bytes) were verified before normal runtime database/principal retirement and NATS revocation. All new private process instances are absent and ports are free; the older excluded instances retain their pre-existing absence. DR1/SB1 match all 40,797 frozen entries and eight configuration receipts.

Two early account-snapshot admission denials remain documented; later normal fresh-account qualification passed before entry. This is not an error-free-startup claim.

## Evidence

- [Actual lifecycle assertions](D:/IFM/Backtesting/B3-Control/financial-lifecycle-b23f2b11d22d45399a6d284959997206/independent-lifecycle-assertions.json)
- [Independent financial durability](D:/IFM/Backtesting/B3-Control/financial-lifecycle-b23f2b11d22d45399a6d284959997206/independent-bear1750-loss-financial-durability-peer-v1.json)
- [Source and fill chronology](D:/IFM/Backtesting/B3-Control/financial-lifecycle-b23f2b11d22d45399a6d284959997206/independent-actual-source-fill-chronology-v1.json)
- [Actual normal-code stop reconstruction](D:/IFM/Backtesting/B3-Control/financial-lifecycle-b23f2b11d22d45399a6d284959997206/readonly-normal-dd1750-loss-stop-table-v1.md)
- [Final independent review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-b23f2b11d22d45399a6d284959997206/independent-final-bear1750-loss-peer-v2.json)
- [Final frozen-reference check](D:/IFM/Backtesting/B3-Control/b5-morning-bear-loss-control-v1/dr1-sb1-after.json)
