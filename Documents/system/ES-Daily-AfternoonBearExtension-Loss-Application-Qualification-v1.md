# Afternoon Bear Extension — application loss qualification

Status: **Passed — one controlled losing full financial lifecycle in isolated V33.** Prepared history was reused, trading state was fresh, DR1/SB1 remain unchanged and development stays stopped. Both Afternoon Bear Extension profit and loss now pass in their respective isolated candidates. This completes **8/8 individual profit/loss lifecycles across four strategies**, across candidate versions. Overall accepted work packages remain **13/20 (65%)**; same-build matrix, whole SP13 and production qualification are separate.

## Actual result

| Item | Observed |
|---|---|
| Case | `B5.AfternoonBearExtension.QualifiedPressure.Loss.v1` |
| Scope | One SyntheticControlled 4 November 2026 ES20261218 lifecycle |
| Initial account | Fresh $100,000 cash, no position |
| Opening / closing | Sell one **5969.75** / buy one **5984.75** |
| Stop / profit target | **5984.75 / 5962.25** |
| Exit | `PLAN.ES_DAILY.TRAILING_STOP` |
| Gross / fees / net | **−$750 / $2 / −$752** |
| Final cash / position | **$99,248 / flat**, financial revision 10 |
| Owned invocation phase | **286.41 seconds** after package validation, including preparation, execution, preservation and shutdown |

Root session 41602 exited 0 on the first financial attempt. Normal completion, reconciliation, retirement, joins, independent economic assertions and safe shutdown passed. This is a controlled application fixture, not a trade replayed from the two-year research corpus. Its declared $2 emulator fees differ from research costs. Expected economics were independently established before execution and excluded from trading runtime inputs.

## Source, history and protection

The existing loss branch from the preserved application qualification fixture was combined with the accepted pressure-qualified neutral-initialization prefix. Entry/preparation bytes through record 1834 remain identical. Post-entry prices were not invented or fitted; provider sequence reassociation is recorded. Original sources/generators remain unchanged. History/calibration values were reused with new source-hash associations, without historical regeneration.

All 1954 original records and leases were acknowledged. Entry trade 1833/quote 1834 supply the short fill. The first exact stop touch is trade 1894, followed by executable quote 1895 at ask 5984.75. Native trade/journal ordinal 1893 excludes the earlier quote-only entry record.

The original unversioned policy remains **full-T15 trailing protection** with target **actual fill minus 7.5 = 5962.25**. This fixture has **no favourable post-entry low**, so the initial stop remains 5984.75 and is touched exactly, without a source gap. The profit target was not reached. Read-only normal-code reconstruction verifies the committed proposal, fill and 60 post-fill observations; these are reconstructed states, not individually persisted stop records. Separate normal component checks prove favourable-price tightening and no widening on adverse rebounds; that path is not claimed as another financial test.

The committed snapshot contains 1800 seconds of pressure coverage, activity 1, efficiency 0.9, five prior Bear sessions with 19 resolved/14 failed waves, and normal `BaselinePressureCompatible` acceptance. No missing-history fallback is used. Historical feature provenance remains `PinnedRawAndExtractedSourceFeatures.NotEventStoreReceipt.v1`. All five target operators approved entry using the accepted explicitly synthetic bearish cohort.

## Durability and preservation

The exact accepted V33 runtime binaries, including native-shutdown coordination and bounded evidence export, were reused without assembly changes. New finite V14 invocation/result scripts retain the accepted execution, financial assertions and cleanup flow; 11 focused checks and independent launch review passed. The existing afternoon preparation allowance and other resource limits are unchanged.

Independent review verifies two filled orders/executions/fees, two balanced durable posting batches at revisions 8/9, flat reconciliation at revision 10, no pending obligations or unconfirmed writes, released capacity/broker ownership and joined writers. The $50,000-per-contract allocation rule remains distinct from $26,001 broker funding ($25,000 margin + $1,000 variation + $1 fee reserve); the explicit case loss cap remains $2,500.

All nine preserved original artifacts match their pins. The full database archive (96,243,537 bytes) and decoded contents (406,319,987 bytes) were verified before normal runtime database/principal retirement and NATS revocation. New private process instances are absent and tested ports are free; older excluded instances retain their pre-existing absence. Final DR1/SB1 verification matches all 40,797 frozen entries and eight configuration receipts.

Two early account-snapshot admission denials remain documented; later normal fresh-account qualification passed before entry. This is not an error-free-startup claim.

## Evidence

- [Actual lifecycle assertions](D:/IFM/Backtesting/B3-Control/financial-lifecycle-701bc2bba8344cdf8c8585bfafcd4218/independent-lifecycle-assertions.json)
- [Independent financial durability](D:/IFM/Backtesting/B3-Control/financial-lifecycle-701bc2bba8344cdf8c8585bfafcd4218/independent-bear-extension-loss-financial-durability-peer-v1.json)
- [Source and fill chronology](D:/IFM/Backtesting/B3-Control/financial-lifecycle-701bc2bba8344cdf8c8585bfafcd4218/independent-actual-loss-source-fill-chronology-v1.json)
- [Final independent review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-701bc2bba8344cdf8c8585bfafcd4218/independent-final-bear-extension-loss-peer-v2.json)
- [Final frozen-reference check](D:/IFM/Backtesting/B3-Control/b5-afternoon-bear-extension-loss-control-v1/dr1-sb1-after.json)
- [Eight-case milestone](ES-Daily-Eight-Individual-Lifecycle-Milestone-v1.md)
