# SF04 monthly and ad hoc acquisition qualification

Revision: 0.1. Status: implemented and focused-qualified in the isolated `C:/repos/ifm-integration-v24` candidate. Normal Development is not promoted or started. IN04 remains deferred. Governing scope: [replacement plan revision 0.3](ScyllaDB-File-Archive-Replacement-Minimal-Implementation-Plan-v0.1.md).

## Delivered

The standalone [acquisition CLI](../../scripts/Storage/EsArchiveAcquisition.py) reuses the existing authenticated Databento HTTP helper and existing binary archives. Its `plan`, `estimate`, `acquire` and `verify` commands support completed monthly ranges and bounded ad hoc requests. Monthly requests split at UTC day boundaries; covered intervals are reused and only gaps are requested. See the [usage guide](../../scripts/Storage/ES-Archive-Acquisition.md).

Local planning, receipt reuse and research selection need no credentials, API server, PostgreSQL or Scylla. Existing research files remain immutable and usable in place. Actual schema is preserved: MBP-1 can supply trades without being relabeled as a trades archive; trades-only files cannot supply quotes. Saved plans and acquisition results can be reused as manifests. Relative new-publication paths and verified sibling lookup for relocated legacy receipts support moving archives between workstations.

New acquisitions require the offline validator to pass a capability handshake before provider access. The [native inspector](../../TomasAI.IFM.Application.MarketData.Rust/examples/inspect_es_archive.rs) uses the existing DBN SDK, fully decodes the binary stream, reports actual schema/instruments/mappings and rejects wrong record types, truncated records and damaged compression. It is a cold acquisition tool, not a strategy-path component. Raw observations remain DBN/Zstandard binary; receipts, request plans and cost state use small JSON control documents outside the trading hot path.

Acquisition has a default **US$0 cap**. Fresh estimates and cumulative reserved spending are checked before data requests. A root lock prevents concurrent acquisition. An unresolved potentially charged attempt blocks automatic retry, including narrowed overlapping requests. Pending bytes are flushed, validated and hashed before immutable publication. Interrupted validated publication can repair its receipt without requesting the data again. No acquisition implicitly imports data into a database or starts an application.

## Qualification evidence

Evidence directory: `D:/IFM/Backtesting/ScyllaFileReplacement/SF04-Qualification-20270101`.

| Check | Result |
|---|---|
| Python offline acquisition tests | 18/18 passed; parent run 0.415 seconds; independently reviewed and rerun |
| Native inspector tests | 4/4 passed; valid raw/compressed records, truncation/compression failure and wrong record type |
| Genuine MBP-1 verification | Existing ESH6 archive fully decoded: 2,789,061 data records, instrument 42140878, publisher 1 |
| Existing archive reuse | Requested trades for 14:25–14:27 UTC on December 23, 2025; reused original MBP-1 in place, no missing interval or new publication |
| Saved-result roundtrip | Reused the saved acquisition result as a manifest; actual MBP-1 schema retained |
| Genuine definition inspection | Existing definition archive decoded: 2 records, same instrument and publisher |
| Frozen references | 259 checked by size/SHA-256; zero mismatches |
| Provider requests / downloads / spend | 0 / 0 / US$0 |

The genuine MBP-1 source is `E:/IFM/.artifacts/es-orderflow-mbp1-20251223-authorized-v2/2025-12-23T1425-2105.mbp-1.dbn.zst` (54,729,358 bytes; SHA-256 `8e58514b6e76988cb50b64ea9956cc1aba4e5f7c8e11c0e429a084cf92250381`). Its original receipt remains unchanged. Full record verification covers the archive envelope, not a claim that the exchange generated observations continuously. Local CLI proofs ran with the API key removed from their child environment. This did not change persisted credentials.

Commands used: `python -m unittest discover -s scripts/Storage -p test_es_archive_acquisition.py -v`; offline Cargo test/build of `--example inspect_es_archive --locked --offline`; CLI `verify` and local-only `acquire` using the original receipt, followed by saved-result reuse. The native executable is `E:/IFM/RustBuildCache/ScyllaSF02/debug/examples/inspect_es_archive.exe`, SHA-256 `91bd95d1ffa64326dbab4188656329b0b9961ae1606f41e6f2c69904820cf868`. Existing unrelated compiler warnings do not affect the four passing tests.

The offline suite covers leap-month/sub-day planning, gap selection, schema capabilities, root protection/locking, relocation, invalid money values, cumulative costs, ambiguous paid responses, partial HTTP bodies, wrong metadata, unavailable validators, valid empty archives and interrupted publication. HTTP acquisition tests use mocked transport. No real provider job is claimed; one is unnecessary for this offline qualification and requires separate spending authorization.

## Remaining integration boundaries

Monthly selection is an explicit exact ES contract request, not automatic front-contract selection or an installed OS schedule. Rollover months require qualified contract/window pieces. SF05 must bind actual instrument definitions/expiry to the application contract and connect published files to application catalog admission; a matching symbol suffix alone is not proof of expiry mapping. Existing parent-symbol archives require their mapping adapter rather than guessed coverage.

SF05 normal file-store startup binding and SF06 cutover/restore remain. Scylla is not retired, original volumes and IFM data are preserved, and normal Development remains unchanged and stopped. No full financial lifecycle or IN04 test was run. DR1/SB1/V33/V8/R24 and research baselines remain preserved. Scheduling, paid backfills and main promotion were not added to SF04.
