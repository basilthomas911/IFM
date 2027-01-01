# Earlier raw-tick coverage and Databento acquisition estimate

Revision: 1.0. Scope: inventory and cost estimate only for the [frozen validation plan](ES-Daily-Earlier-Raw-Tick-Validation-Plan-v1.0.md). No download, strategy replay, application change or Development startup. IN04 remains deferred.

## Local coverage

The inspection read metadata from **10,681 DBN files**, traced the existing research input plans and consulted the December 10 acquisition audit. File copies, quotes, bar archives and test fixtures are not counted as additional genuine trade coverage.

| Required interval | Available local input | Acquisition finding |
|---|---|---|
| January–December 2022 | Existing research uses one-second bars beginning May 2; no qualifying ES trade archive found | Acquire the full year of raw trades, including overnight observations |
| January–December 2023 | One-second bars; no qualifying ES trade archive found | Acquire the full year of raw trades |
| January–November 2024 | One-second bars; no qualifying ES trade archive found | Acquire missing raw trades |
| December 2024 | Genuine ESZ4/ESH5 trade archives and 21 existing daily raw inputs, December 2–31 | Reuse; do not purchase again |
| Pre-2022 context | No qualifying 2021 ES raw trade archive or one-second-close history found in the inspected sources | Include causal training, quarterly scaling and indicator context in the request plan |

December's 21 prepared days contain **6,567,191 raw observations**. This is an input-file count, not 21 guaranteed tradable days. The source ESZ4 archive covers December 1 at 23:00 UTC through December 19 at 23:00 UTC; ESH5 continues from that exact boundary into March 2025. Both source files still match their existing byte counts and SHA-256 receipts. The latter archive's full size/count must not be attributed solely to December.

These days were previously researched and remain prior-exposed data. The earlier bars likewise remain prior-exposed at bar resolution; changing to raw ticks does not create a completely untouched market-regime holdout.

## Current account-specific estimate

Databento metadata responses were captured at approximately **2027-01-01 05:54 UTC**. Requests use `GLBX.MDP3`, calendar-front `ES.c.0`, schema `trades`, with full-day/overnight coverage rather than RTH-only sampling. Start is inclusive and end exclusive. Existing December begins at `2024-12-01T23:00:00Z`; the missing 2024 request ends there.

| Request | Estimated records | Estimated US$ |
|---|---:|---:|
| 2022 raw trades | 133,133,787 | 166.64 |
| 2023 raw trades | 100,835,906 | 126.22 |
| January–November 2024 raw trades | 88,487,680 | 110.76 |
| **Missing scored raw ticks subtotal** | **322,457,373** | **403.62** |
| April–December 2021 raw context | 52,979,691 | 66.31 |
| January–March 2021 observed one-second bars for quarterly denominator | 2,758,159 | 0.00 |
| Conservative same-contract one-minute seed envelope | 1,916,844 | 0.00 |
| Conservative contract-definition envelope | 11,227 | 0.00 |
| **Estimated acquisition total** | | **469.93** |

Totals use unrounded API values. No MBP-1/full quote history is included: the frozen research validation requires trade observations and the existing modeled execution costs, not a new quote-driven execution experiment. Later application/execution comparisons can request quotes separately.

The raw-trade requests total **375,437,064 records / 18,020,979,072 billable uncompressed bytes**, approximately 16.78 GiB. Compressed download size and prepared working storage will differ; they have not been quoted as exact sizes. Current free space was approximately 220 GiB on D: and 879 GiB on E:, sufficient for these source files without cleanup. Prepared intermediates still need a bounded storage policy.

The one-minute/definition requests cover a conservative whole-contract envelope for ES H/M/U/Z contracts in 2021–2025. They are not a proposed download of every overlapping bar: narrow to missing seed/definition windows after checking local coverage. Their current quoted price is zero, not a guarantee of future pricing. No duplicate raw December cost is included.

Databento's [metadata API](https://databento.com/docs/api-historical?lang=python) describes `get_cost` as a request-specific estimate reflecting applicable plan discounts. Actual billing depends on delivered bytes. Requote the exact final contract/time windows before purchase. A **US$500 proposed ceiling** would cover this estimate with about US$30 headroom; it is a recommendation, not an approved budget or purchase.

## Why context reaches into 2021

January 2022 Morning Bull calibration needs July–December 2021 causal training waves. Those waves need prior indicator seeds and their own quarterly scaling. A July 1 trading session can contain June 30 Globex observations, so stopping the context at July 1 midnight would be unsafe.

For cost planning, April–December 2021 raw trades provide a conservative envelope containing the Q2 anchor, pre-July waves, Q3/Q4 anchors and the training months. January–March 2021 observed one-second closes supply the Q2 denominator without needing raw ticks for that denominator. This extends the plan's provisional June context boundary; it changes no economic rule. Raw ticks can supply subsequent observed one-second closes causally.

Before acquisition/admission, confirm the frozen detector's precise training-wave boundary and the last-2,000 completed five-minute same-contract seed requirement for every contract. Use only the seed fallback already allowed by the frozen recipe. The current one-minute envelope begins February 2021, before the April raw context. It is an acquisition allowance, not proof that each contract already has 2,000 ready bars. If exact preparation reveals an earlier requirement, version the request and estimate explicitly rather than silently starting with empty state.

## Evidence, limitations and next gate

Saved research evidence is in [earlier-raw-tick-inventory-cost-v1](D:/IFM/Backtesting/Research/earlier-raw-tick-inventory-cost-v1):

- [Header inventory summary](D:/IFM/Backtesting/Research/earlier-raw-tick-inventory-cost-v1/inventory-summary.json), full DBN metadata inventory and earlier ES archive list.
- [Exact API requests and estimates](D:/IFM/Backtesting/Research/earlier-raw-tick-inventory-cost-v1/cost-estimates.json), including records, billable size and dataset availability.
- [December source verification](D:/IFM/Backtesting/Research/earlier-raw-tick-inventory-cost-v1/december-2024-source-verification.json) and daily raw-input coverage.
- [Preservation verification](D:/IFM/Backtesting/Research/earlier-raw-tick-inventory-cost-v1/verification.json): 259 frozen/source/reference files checked against captured hashes; all matched.

Ten header exceptions were recorded: nine malformed/truncated test-fixture files and one large 2026 option-definition metadata header. Twelve zero-start synthetic ESZ6 fixture headers were excluded from earlier coverage. Three protected locations were not inspected: `E:/IFM/.artifacts/aws-backup-session`, `E:/IFM/ArtifactMigration/20261107/originals` and `E:/IFM/Backtesting/control/private`. Thus the finding is **no additional qualifying earlier ES raw archive found in inspected locations**, not proof that an inaccessible backup contains none. No permissions were changed.

This completes the requested inventory/estimate deliverable, not all V01 admission checks. Exact calendar/holiday/roll mapping, requested-session ledger, prehistory readiness and record-level gap/order/integrity qualification remain for the acquisition/preparation gate. Existing plan date rosters are input records, not an independently verified exchange calendar. The frozen controls and economics remain unchanged. New paid downloads need separate budget approval; no data was downloaded and no replay ran here.
