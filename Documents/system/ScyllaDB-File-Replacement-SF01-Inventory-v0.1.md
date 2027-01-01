# ScyllaDB file replacement — SF01 inventory

Revision: 0.2. Scope: read-only source/archive/database inventory supporting SF01 and SF02 of the [replacement plan revision 0.3](ScyllaDB-File-Archive-Replacement-Minimal-Implementation-Plan-v0.1.md). Original filename retained.

**Status: SF01 inventory complete for the minimal replacement scope.** Docker has been restored and the existing Scylla keyspaces, raw tables, physical-size estimates, partition identities and bounded date endpoints have been inspected read-only. Potentially unique observations remain preserved in the original `docker_scylla` volume. File/row equivalence, conversion and service retirement remain SF05/SF06 gates; this inventory does not authorize deleting data or claim complete continuous historical coverage.

No downloads, provider requests, Development startup, IN04 test or frozen-data edits were performed. The parent restored the existing Docker daemon under the user's instruction; this inventory issued only schema/metadata, bounded SELECT queries and `nodetool tablestats`, with no schema initialization, data writes, repairs, exports or deletion. This document is candidate-only. DR1/SB1/V33/V8/R24 and research baselines remain preserved.

## Storage boundary and consumers

The current `ApplicationStorageConnections.Create` binds `TradeTickQuoteDbConnection` to `System.Data.ScyllaDb` and all twelve listed domain contexts to PostgreSQL. Scylla raw tables are `tick_trade_data`, `tick_quote_data`, `tick_trade_batch_data`, `tick_trade_batch_manifest`, `futures_tick_data`, `futures_tick_data_by_time` and `futures_option_tick_data`; `ifm_recovery_probe` is infrastructure only. The manifest and indexes are raw-data support, not portfolio/accounting state.

| Source boundary | Observed dependency | Replacement scope |
|---|---|---|
| `Application.Api.Server.Core/HostedServices/RawFuturesStorageConsumer.cs` | Background consumer writes raw batches to `TradeTickQuoteDb` before acknowledging NATS delivery | SF03/SF05; do not change financial ownership |
| `Domain.MarketData.Feed/TickAggregation/Realtime/Projector/TickAggregationRealtimeProjector.cs` | Trade and quote persistence delegates to the raw owner | SF03/SF05; replace destination rather than recreate source data |
| `Application.Api.Server.Core/Startup/Application/StoredSessionIndicatorSeedReader.cs:338-356` | Streams or reads raw trade windows for historical startup/repair | SF02 required |
| `Application.Api.Server.Core/Startup/Application/ApiApplicationStartupActivities.cs:624` and `Startup/ParameterSets/RsiHistoricalPilotStartup.cs:58` | Tick at or before the historical cutoff | SF02 required |
| `Application.Storage/MarketDataDb/MarketDataDbContext.cs` | Futures tick reads, identities, HLV and raw writes delegate to `TradeTickQuoteDb` | SF02 read coverage; preserve existing public contract |
| `Domain.MarketData.Feed/Query/Extensions/MarketDataFeedQueryApiExtensions.cs` and `FuturesTickData/Query/GetLastFuturesTickData.cs` | Latest persisted futures tick lookup | SF02 required; include empty scopes |
| `Application.Api.Server.Core/MarketData/VxBootstrapPriceService.cs` | Reads latest raw futures trades for VX | Dormant under ES-only; reject explicitly if later enabled without support |
| Option query/read methods on the same context | Retained options tick/Greek reads and writes | Dormant workload; preserve original data, no implicit Scylla fallback after retirement |
| `Application.Backtesting.RunHost/ReplayArchiveRawDbContextFactory.cs` | Overrides only selected raw trade reads; other methods fall through to the original context | Reuse boundary but remove required ES fallthrough in SF02/SF05; preserve replay clock semantics |

The `ITradeTickQuoteDbReadContext` surface currently contains these futures operations: `GetRawFuturesTradeWindowAsync`, `GetLatestRawFuturesTradesAsync`, `GetFuturesTickDataAsync`, `GetLastFuturesTickDataAsync`, `GetFuturesTickAtOrBeforeAsync`, `GetLastFuturesTickDataIdAsync`, `GetFuturesTickHLVDataAsync`, plus `StreamRawFuturesTradeWindowAsync` through `IStreamingRawFuturesTradeReader`. Of these, `GetLatestRawFuturesTradesAsync` is currently used by dormant VX bootstrap and selects the newest 64 original rows; do not promote that workload into active ES scope. The existing context has no raw quote-read method: qualify a minimal typed quote-read boundary for archive consumers rather than claiming the old interface already covers quotes. Option ID/data/latest methods are separate retained methods. SF02 must distinguish source observations from legacy persisted tick identities; do not silently invent equivalent IDs for DBN rows.

Normal registration still requires the raw connection at `DependencyInjection/Storage/RegisterStorageServices.cs:159-160` and context/schema registration at 265-266. `StorageWorkloadSelection.Normal` requires Scylla; the no-Scylla selection is currently authenticated replay-specific. `ApplicationSchemaInitializer.cs:31-52` selects the raw schema and guards the bypass with replay/workload identity. `RegisterRecoveryServices.cs:155-156` registers a Scylla capability probe. The separate `Application.MarketData.Host/Hosting/BackendServices.cs:60/126/142` also registers raw storage. The SetClosingPrice scheduled worker reaches latest futures ticks through the normal query API. Backup/restore tooling and Docker compose also reference Scylla. These are SF05/SF06 composition changes, not reasons to broaden the reader implementation into a financial rewrite.

## Existing archive evidence and limits

Reused evidence root: `D:/IFM/Backtesting/Research/earlier-raw-tick-inventory-cost-v1`.

- `dbn-header-inventory.json`: 10,681 files inspected by the prior inventory at 2027-01-01 05:54 UTC; 10 header errors. The current inventory reuses that metadata rather than rescanning drives.
- `inventory-summary.json` and `es-earlier-archives.json`: source/schema classification and earlier coverage.
- `december-2024-source-verification.json`: exact original file bytes, hashes and source request boundaries for ESZ4/ESH5.
- `verification.json`: the prior verification recorded 259 frozen/source/reference files checked. This task did not repeat all 259 checks. It rechecked the first three saved reference entries: selected profile (14,983 bytes), frozen profile (14,983 bytes), selected Morning-Bear-only tier sizing policy (4,048 bytes); all three still match saved length and SHA-256.

The prior scan excluded protected `E:/IFM/.artifacts/aws-backup-session`, `E:/IFM/ArtifactMigration/20261107/originals` and `E:/IFM/Backtesting/control/private`. Counts include duplicates and synthetic qualification copies and are not unique session coverage.

| ES-symbol-filtered schema | Header entries |
|---|---:|
| trades | 31 |
| MBP-1 | 68 |
| MBP-10 | 30 |
| BBO-1s | 1,394 |
| definition | 15 |
| OHLCV-1m | 644 |
| OHLCV-1s | 90 |
| OHLCV-1d | 26 |

The filter matches metadata symbols `ES[HMUZ]...`, `ES.c.0`/related continuous forms or `ES.FUT`. Metadata with empty symbols and copied/synthetic files needs separate provenance; absence from this count does not establish absence from disk. Header request envelopes alone do not prove usable records throughout the interval. Some saved fields named `StartUtc`/`EndExclusiveUtc` contain offset-aware Eastern display strings: machine admission must use authoritative `StartNs`/`EndNs`, not assume those strings are UTC.

## Original raw-trade roots

All intervals below are source-request envelopes, not a claim of new full-record qualification. Exact contract mappings, calendars and existing study manifests remain authoritative.

| Root under `E:/IFM/.artifacts/` | Known source coverage |
|---|---|
| `es-raw-dec2024-nov2025` | ESZ4 Dec 1–19 2024; ESH5 Dec 19 2024–Mar 20 2025; ESM5 Mar 20–Jun 19; ESU5 Jun 19–Jul 31 and Aug 29–Sep 18; ESZ5 Sep 18–Nov 2. Individual exact contracts; do not assume continuity through intervals absent from this list |
| `backtest-nov2025-sep2026/ES/trades.dbn.zst` | ES.FUT, Oct 31 2025 20:00 through Sep 30 2026 20:00, saved offset-aware Eastern envelope |
| `es-backtest-october-2026/trades.dbn.zst` | ES.FUT, Sep 30–Oct 31 2026 |
| `es-iti-nov2026-shifted-study/ES/trades.dbn.zst` | ESZ6, Oct 31–Nov 30 2026 |
| `es-december-2026-raw-trades-v1/ES-calendar-front-dec2026-trades.dbn.zst` | ES.c.0, Nov 30–Dec 31 2026 |
| `es-december-2026-raw-trades-v1/ESH7-nov1-dec19-raw-warmup.dbn.zst` | ESH7 same-contract warmup, Oct 31–Dec 18 2026 |

Additional exact ESH7 warmup sources under `E:/IFM/Backtesting/`: `IN04-H2History-20261231-v1` (Dec 17–30), `IN04-JanuaryHistory-20270104-partial-v1` (Dec 30–31 16:30 ET) and `IN04-JanuaryHistory-20270104-tail-v1` (Dec 31 16:30–17:00 ET). Their existence does not authorize resuming IN04.

The earlier inventory found no qualifying local ES raw-trade coverage for 2022, 2023 or January–November 2024 in the inspected sources. Those earlier studies largely use bars. December 2024 has 21 existing prepared raw days, Dec 2–31, with 6,567,191 original observations. Preserve these and the existing 2025–2026 research inputs in place. Older missing raw years are deferred acquisition, not a reason to rewrite or discard baseline files.

## Genuine MBP-1 fixtures and ad hoc roots

| Root under `E:/IFM/.artifacts/` | Known scope |
|---|---|
| `es-orderflow-mbp1-20251223-authorized-v2/2025-12-23T1425-2105.mbp-1.dbn.zst` | Genuine ESH6, Dec 23 2025 09:25–16:05 ET; existing file rechecked present; suitable bounded SF02 fixture |
| `es-orderflow-mbp1-20260323/2026-03-23T1725-1745.mbp-1.dbn.zst` | ESM6, Mar 23 2026 13:25–13:45 ET |
| `es-orderflow-mbp1-20260402/2026-04-02T1835-1920.mbp-1.dbn.zst` | ESM6, Apr 2 2026 14:35–15:20 ET |
| `es-orderflow-mbp1-20260624-router-r23-v1/2026-06-24T1855-1945.mbp-1.dbn.zst` | ESU6, Jun 24 2026 14:55–15:45 ET |
| `es-orderflow-mbp1-20261015` | Targeted afternoon application qualification quotes; exact scope from its receipt |
| `morning-bull-independent-mbp1-202506-202609-v1` | 35 previously selected quote-backed sessions; files/receipts support independent research |
| `morning-bull-high-atr-mbp1-v1` | 24 previously selected high-ATR quote-backed sessions across 2025–2026 |
| `af-bull-loss-entry-probes-2026-v1` | Three roughly ten-second Mar 23/Apr 2/May 6 windows; not full sessions |

Trades-only archives cannot supply genuine quote history; BBO-1s is sampled and cannot be substituted silently for event-driven MBP-1. Existing MBP-10 originals may be read through the retained decoder/top-of-book normalization, without purchasing live MBP-10 or changing baseline records. `D:/IFM/Backtesting/SP16-Bounded` contains selected/copied source files; use their provenance manifests, not filename envelopes alone.

## Live journals and unique Scylla preservation

Read-only listing of `C:/Users/basil/AppData/Local/IFM/RawFuturesStorage` found one `.bin`, two `.intent` files and one `.lock`, but no `.wal` files. This does not prove any retained live trade/quote coverage; the journal must not be assumed to replace historical Scylla contents merely because the directory exists.

The first inventory was blocked by the unavailable Docker API. That blocker is now resolved: Docker29.10.1 and the existing `ifm-scylladb` container were restored, using external volume `docker_scylla` mounted at `/var/lib/scylla`. The existing Docker data VHD remains `D:/Docker/wsl/data/disk/docker_data.vhdx`; its configured location was unchanged. The small boot image on C: is not the data disk.

### Read-only database inspection

Evidence root: `D:/IFM/Backtesting/ScyllaFileReplacement/SF01-Inventory-20270101`. `summary.json`, `keyspaces.json`, `tables.json`, per-keyspace column inventories, raw `nodetool` output, partition lists and `observed-endpoints.json` retain the inspection results. CQL metadata reported42 keyspaces and475 tables. `nodetool` separately reported476 total tables; its physical statistics and CQL schema enumeration are distinct observations, not a row-count reconciliation.

| Keyspace | Observed role | Physical live SSTable bytes |
|---|---|---:|
| `trade_tick_quote_test_db` | Active Development raw owner | 25,135,849,723 |
| `trade_tick_quote_backtest_db` | Older imported historical tick indexes | 4,944,728,303 |
| `market_data_test_db` | Retained legacy raw/projection data | 1,504,119,495 |

These are live physical table bytes, not database-volume allocation or unique logical record sizes. Snapshot bytes may share underlying files; do not add them as independent recoverable data. `number_of_partitions_estimate` is an estimate, not an exact row/trade count. No unbounded `COUNT(*)`, full-table content hashing or export was run.

The active raw owner contains all eight planned tables. Its `tick_quote_data` has23,108,353,955 live bytes, with57 estimated partitions; `tick_trade_data` has2,027,466,931 bytes, with6,087 estimated partitions. Both raw batch tables and the infrastructure probe reported zero live SSTable bytes. The small legacy futures and option tick tables are retained test/sample records, not genuine research history.

Bounded `SELECT DISTINCT` partition inventories used a10,000-partition limit and did not reach it:

| Keyspace/table | Observed partitions | Breakdown |
|---|---:|---|
| Active `tick_trade_data` | 5,915 | 9 futures partitions: 7 market-contract names and2 test scopes; 5,906 option partitions |
| Active `tick_quote_data` | 39 | 29 futures partitions: 7 market-contract names and22 test scopes; 10 option partitions |
| Backtest `futures_tick_data` | 30 | 9 ES and21 VX contract partitions |
| Backtest `tick_trade_data` / `tick_quote_data` | 0 / 0 | No observed partitions in these two tables |
| Legacy MarketData `tick_trade_data` / `tick_quote_data` | 75 / 35 | Trades: 5 futures and70 options; quotes: 25 futures and10 options, including test scopes |

Only fixed-partition first/last queries were used for date endpoints; they do not prove that every intervening day or tick is present:

| Active contract | Raw trade value-date endpoints | Quote value-date endpoints |
|---|---|---|
| ES20261218 | 2026-09-28 to2026-12-15 | 2026-09-28 to2026-12-18 |
| ES20270319 | 2026-12-18 only | 2026-12-18 only |
| VX20261021 | 2026-09-28 to2026-10-20 | Same dates |
| VX20261118 | 2026-09-28 to2026-11-17 | Same dates |
| VX20261216 | 2026-10-21 to2026-12-15 | Same dates |
| VX20270120 | 2026-11-18 to2026-12-18 | Same dates |
| VX20270217 | 2026-12-18 only | 2026-12-18 only |

Backtest ES contract endpoint envelopes are: ES20251219 Nov3–Dec19 2025; ES20260320 Nov3 2025–Mar20 2026; ES20260618 Nov3 2025–Jun18 2026; ES20260918 Nov3 2025–Sep18 2026; ES20261218 Nov18 2025–Oct30 2026; ES20270319 Jan13–Oct30 2026; ES20270617 Jul13–Oct30 2026; ES20270917 Aug3–Oct15 2026; ES20271217 Sep25–Oct16 2026. These older broad ES.FUT imports include non-front contracts. Existing original file request envelopes overlap them, but no row/byte equivalence is asserted. Preserve this keyspace rather than treating it as disposable merely because the current harness uses files.

The legacy MarketData raw ES20261218 and VX20261021/VX20261118 endpoints are Sep28–Oct9 2026. The active keyspace extends later. A matching prefix envelope does not establish duplicate contents. Old non-raw/financial/domain keyspaces remain untouched; their presence is not evidence that they are active authoritative stores after the PostgreSQL migration.

### Preservation disposition

- Treat broad ES quotes, all VX/options observations and original provider/IFM metadata as **potentially unique** until exact replacement coverage is verified. Existing selected quote-backed files do not demonstrate a complete local substitute for the Scylla quote envelopes above.
- Raw trades and backtest indexes overlap known DBN source envelopes. Keep both the original files and `docker_scylla`; no whole-table equality or automatic replacement claim is made.
- Keep synthetic/sample scopes separate from genuine research coverage and retain them without introducing them into archive selection.
- The original volume and its existing snapshots remain preserved. This task did not create a new independent backup/export or authorize retirement/deletion. SF05 requires usable active ES file coverage; SF06 must verify restore/preservation before service retirement. Converting unrelated retained history remains deferred rather than blocking SF03.

## SF02 requirements and research independence

Use genuine local files for focused decoder/read comparisons; do not download or run Development. Preserve trade multiplicity, event/receive timestamps, original provider ordering and exact contracts. Application replay must respect availability cutoffs. Select one source per interval/type instead of concatenating overlapping copies. Read active journals only through an explicit stable committed boundary; respect existing owner and retention leases.

Ad hoc research remains: select bounded dates/schema, reuse existing files, estimate/approve only missing acquisition, prepare once and run repeatedly. It requires no API, Scylla or application PostgreSQL catalog. Keep direct files/manifests and existing memory-mapped binary research inputs usable; monthly archive publication is not an admission prerequisite. Archive registration can occur later when normal application discovery needs it. New observations never silently replace a frozen study's pinned source.

The parallel source-consumer inventory confirms the reachable ES/dormant split above. SF01's source/archive/database inventory and preservation disposition are now established. Remaining implementation gates are record-level admission of the selected startup window, actual file replacement/restore qualification and ownership/provenance of any additional protected archives. No blanket continuous MBP-1 corpus, complete row-level equivalence or Scylla retirement is claimed.
