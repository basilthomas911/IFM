# Afternoon Bull Fade — application loss qualification

Status: **Passed — one controlled losing full financial lifecycle in isolated V33.** Prepared history was reused, trading state was fresh, DR1/SB1 remain unchanged and development stays stopped. Both Afternoon Bull Fade profit and loss have passed in their respective isolated candidates. Overall accepted work packages remain **13/20 (65%)**. Seven of eight individual lifecycle cases have passed across candidate versions; Afternoon Bear Extension loss remains. This is not a same-build matrix or whole SP13 acceptance.

## Actual result

| Item | Observed |
|---|---|
| Case | `B5.AfternoonBullFade.QualifiedPressure.Loss.v1` |
| Scope | One SyntheticControlled 4 November 2026 ES20261218 lifecycle |
| Initial account | Fresh $100,000 cash, no position |
| Opening / closing | Sell one **6010.25** / buy one **6020.25** |
| Exit | `PLAN.ES_DAILY.TRAILING_STOP` |
| Gross / fees / net | **−$500 / $2 / −$502** |
| Final cash / position | **$99,498 / flat**, financial revision 10 |
| Owned invocation phase | **296.57 seconds** after package validation, including preparation, execution, preservation and shutdown |

Root session 93012 exited 0 on the first financial attempt. Normal completion, reconciliation, retirement, joins, independent economic assertions and safe shutdown passed. This is a controlled application fixture, not a trade replayed from the two-year research corpus. Its declared $2 emulator fee model differs from research costs. Expected economics were established before execution and excluded from runtime inputs.

## Source, history and protection

The existing loss-price branch was taken from the preserved legacy application qualification fixture. The accepted pressure-qualified preparation and entry prefix were retained byte-for-byte through record 1834. Existing post-entry records were matched by event time/action; only provider sequence numbers were reassociated to compact ordinals. Original files and generators remain unchanged. Calibration/history values were reused; new source-hash associations were repinned without historical regeneration or invented prices.

All 1954 source records and leases were acknowledged. Entry trade 1833/quote 1834 supply the short fill. The first trailing-stop breach is trade 1894, followed by executable quote 1895. Native trade/journal ordinals exclude quote-only records.

The original unversioned policy is unchanged: **10-point trailing width**, initial short stop **6020.25**, logical midpoint target **6005.125**, executable target **6005.00**. The post-fill low at **6010.00** ratchets the stop to **6020.00**. The next crossing observation and executable ask are **6020.25**: a genuine 0.25 source gap, without an additional slippage-model adjustment. The midpoint target was not reached. Read-only reconstruction uses the normal monitor, committed proposal, actual fill and 60 post-fill observations; these are reconstructed states rather than individually persisted stop records.

The committed snapshot contains 1800 seconds of complete pressure coverage, activity 1, efficiency 0 and zero gap-volume share; five prior sessions contain 31 resolved and 13 failed waves. Normal assessment returns `BaselineOutsideFailureState`, a valid complete-input branch rather than missing-history fallback. Provenance remains `PinnedRawAndExtractedSourceFeatures.NotEventStoreReceipt.v1`. All five target operators approved the entry.

## Financial durability and preservation

The exact accepted V33 runtime binaries, including the qualified native-shutdown coordination fix, were reused without rebuilding or changing application assemblies. New finite V13 invocation/result scripts retain the accepted execution, financial assertions and cleanup flow; 11 focused invocation checks and independent packet review passed. The afternoon 240-second preparation allowance is reused; other resource limits are unchanged.

Independent financial review verifies two filled orders/executions/fees, two balanced durable posting batches at revisions 8/9, flat reconciliation at revision 10, no pending obligations or unconfirmed writes, released capacity/broker ownership and joined writers. The $50,000-per-contract allocation rule remains distinct from $26,001 broker funding ($25,000 margin + $1,000 variation + $1 fee reserve); the explicit case loss cap remains $2,500.

All nine preserved original artifacts match their pins. The full database archive (95,987,460 bytes) and decoded contents (406,335,616 bytes) were verified before normal runtime database/principal retirement and NATS revocation. All new private process instances are absent and tested ports are free; older excluded instances retain their prior absence. Final DR1/SB1 verification matches all 40,797 frozen entries and eight configuration receipts.

Two early account-snapshot admission denials remain documented; later normal fresh-account qualification passed before entry. This is not an error-free-startup claim.

## Evidence

- [Actual lifecycle assertions](D:/IFM/Backtesting/B3-Control/financial-lifecycle-d120dadaa5a54d2bb1f6e0a94bedee0b/independent-lifecycle-assertions.json)
- [Independent financial durability](D:/IFM/Backtesting/B3-Control/financial-lifecycle-d120dadaa5a54d2bb1f6e0a94bedee0b/independent-fade-loss-financial-durability-peer-v1.json)
- [Source and fill chronology](D:/IFM/Backtesting/B3-Control/financial-lifecycle-d120dadaa5a54d2bb1f6e0a94bedee0b/independent-actual-loss-source-fill-chronology-v1.json)
- [Final independent review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-d120dadaa5a54d2bb1f6e0a94bedee0b/independent-final-fade-loss-peer-v2.json)
- [Final frozen-reference check](D:/IFM/Backtesting/B3-Control/b5-afternoon-bull-fade-loss-control-v1/dr1-sb1-after.json)
