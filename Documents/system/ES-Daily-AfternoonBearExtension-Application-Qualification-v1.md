# Afternoon Bear Extension — basic application profit qualification

Status: **Passed — one controlled profitable full financial lifecycle in V32.** The separate [Afternoon Bear Extension loss lifecycle](ES-Daily-AfternoonBearExtension-Loss-Application-Qualification-v1.md) now also passes in V33. B5 profit expansion is 3/3 and [individual lifecycle coverage is 8/8](ES-Daily-Eight-Individual-Lifecycle-Milestone-v1.md), across isolated candidate versions. The original profit evidence below retains its V32 scope; this is not a same-build matrix claim. Development stays stopped; DR1/SB1 and earlier evidence are preserved. Accepted work packages remain **13/20 (65%)**; broader matrix and whole SP13 acceptance are separate.

## Actual result

| Item | Observed |
|---|---|
| Case | `B5.AfternoonBearExtension.QualifiedPressure.Profit.v1` |
| Scope | One SyntheticControlled 4 November 2026 ES20261218 lifecycle |
| Initial state | Fresh $100,000 account, no position; prepared history reused |
| Opening / closing | Sell one **5969.75** / buy one **5962.25** |
| Exit | `PLAN.ES_DAILY.PRICE_TARGET` |
| Gross / fees / net | **$375 / $2 / $373** |
| Final cash / position | **$100,373 / flat**, financial revision 10 |
| Owned invocation phase | **297.03 seconds** after package validation, including preparation, execution, preservation and shutdown |

Root session 41105 exited 0 on the first financial attempt. Normal completion, reconciliation, retirement, joins, independent assertions and safe shutdown passed. This is a controlled application case, not a two-year research replay or production deployment. The declared $2 emulator fees differ from research costs. Expected results are excluded from trading runtime inputs.

## Shared runtime and fixture inputs

The exact accepted V32 parent/child binaries were reused: no strategy, risk, single-actor, emulator or financial assembly was changed or rebuilt. New finite V11 invocation/result scripts select this case while retaining the accepted execution, financial assertions and cleanup flow. Eleven focused invocation checks and independent launch-packet review passed.

An initial pure preflight rejected an inherited bullish EMA template. The rejection remains preserved. The final fixture explicitly declares a synthetic bearish cohort: EMA20=5998, EMA50=6000, EMA200=6002, ATR14=10. It does not claim historical EMA publication. Source prices, strategy rules, costs and expected economics were unchanged. Serialized normal materialization passed for all four snapshots, with all five Afternoon Bear Extension operators approving the final case.

Prepared history was reused without regeneration. The committed pressure interval has 1800 seconds of coverage, activity 1, efficiency 0.9 and zero gap-volume share. Five prior Bear sessions contain 19 resolved/14 failed waves. The normal failure-conditioned assessment accepts `BaselinePressureCompatible`, exercising the actual pressure branch without missing-history fallback. Historical feature provenance remains `PinnedRawAndExtractedSourceFeatures.NotEventStoreReceipt.v1`.

The original DBN source SHA is `72e2be7bb1ca5cc68fa51a95d8ef18dc7e27e1559f42e79d2aee29ee61ce424d`. Actual preparation ends at record 1832; all 1954 records were acknowledged. Trade 1833/quote 1834 supply entry; the first post-entry target touch is trade 1894, followed by closing quote 1895. Native trade/journal ordinals exclude quote-only records.

## Protection and financial durability

The unchanged original policy uses a **15-point trailing width**, initial short stop **5984.75**, and target **actual fill minus 7.5 = 5962.25**. Read-only normal-code reconstruction from committed inputs and 60 post-fill observations confirms the carried trailing stop is **5977.25** at the actual target exit. These are reconstructed states, not individually persisted stop-state records.

Actual risk loss charge is **$777** against the explicit $2,500 case cap. The **$50,000-per-contract allocation rule** remains separate from **$26,001 broker funding**: $25,000 margin + $1,000 variation reserve + $1 fee reserve.

Independent review confirms two filled orders, two executions/fees, two balanced durable trade postings, flat revision 10, no pending obligations or unconfirmed writes, released capacity/ownership and joined financial writers. All nine preserved originals match their pins. The full PostgreSQL archive (96,312,297 bytes) and decoded contents (406,332,768 bytes) were verified before normal runtime database/principal retirement and NATS revocation.

All five new private process instances are absent and the tested ports are free. The five older excluded instances were already absent before this task and remain absent; this run did not stop them. Final DR1/SB1 verification matches all 40,797 frozen entries and eight configuration receipts.

Two startup account observations were refused before snapshot admission. Their original error records remain retained; later fresh-account readiness qualified before entry. This is not an error-free-startup claim, and no first-successful-callback timestamp is invented.

## Evidence

- [Actual lifecycle assertions](D:/IFM/Backtesting/B3-Control/financial-lifecycle-23882a050f2f4bf8a63be8b881c3bdc3/independent-lifecycle-assertions.json)
- [Independent financial durability review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-23882a050f2f4bf8a63be8b881c3bdc3/independent-bear-extension-financial-durability-peer-v1.json)
- [Source/fill chronology](D:/IFM/Backtesting/B3-Control/financial-lifecycle-23882a050f2f4bf8a63be8b881c3bdc3/independent-actual-source-fill-chronology-v2.json)
- [Normal protection levels](D:/IFM/Backtesting/B3-Control/financial-lifecycle-23882a050f2f4bf8a63be8b881c3bdc3/readonly-afternoon-bear-extension-stop-reconstruction-v1.md)
- [Final independent review](D:/IFM/Backtesting/B3-Control/financial-lifecycle-23882a050f2f4bf8a63be8b881c3bdc3/independent-final-bear-extension-peer-v2.json)
- [Final frozen-reference check](D:/IFM/Backtesting/B3-Control/b5-afternoon-bear-extension-profit-control-v1/dr1-sb1-after.json)
