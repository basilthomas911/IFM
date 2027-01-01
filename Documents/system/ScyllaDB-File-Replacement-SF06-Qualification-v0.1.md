# SF06 ES file default, restore and Scylla retirement

Revision: 0.1. Status: **completed for the local ES storage cutover** on January 1, 2027. Normal source: `C:/repos/IFM`. Development and financial execution remain stopped; IN04 remains deferred. No provider requests, paid downloads, volume deletion or legacy-data deletion occurred.

## Result

- ES-only API/Market Data defaults select `Storage:RawStore=FileArchive` and the explicit configuration at `D:/IFM/MarketData/ESArchive/configuration/es-file-store.json`.
- The ordinary VS Code `Start-IFMDevelopment.ps1` path prepares the file-mode Manager using the existing helper, preserving financial owner paths. Its `-NoBuild -PrepareOnly` qualification launched no applications. Both API and native children explicitly receive the file configuration, EsOnly workload and matching native library.
- The main native Host, API and Manager packages were built. An independently hash-verified native package is retained at `D:/IFM/Packages/ESFileStore-SF06/MarketDataHost`.
- `ifm-scylladb` drained and stopped cleanly, exit code **0**, at `2027-01-01T21:02:32.890355791Z`. Runtime restart policy is **no**. Its original container, image, `docker_scylla` volume and data mount remain intact. PostgreSQL and NATS remained running and healthy.
- Scylla compose now requires explicit `legacy-scylla` selection. Development Scylla backup/portable-snapshot defaults are disabled; PostgreSQL backup selection is unchanged. Already stopped legacy Manager/backtest services remain preserved.

## Coverage and restore

Six existing current ES sources passed original receipt length/SHA checks and full SDK decoding. The actual current ESH7 definition is instrument **42140860**, publisher **1**, expiration **1805463000000000000**, canonical contract **ES20270319**. The broad December continuous file contains different underlying contracts; it was not relabeled wholesale as ESH7.

The active archive scope is the last completed session, **December 31**, spanning December 30 23:00 UTC through December 31 22:00 UTC. Two exact trade files supply **434,481 original observations**. Wider H2 sources remain preserved and catalogued for explicit repair rather than repeatedly decoded at every startup. Archive-local legacy IDs use documented, nonoverlapping `1<<60` ranges; they are not provider sequences or original Scylla IDs. The native sequence reservation was inspected and left unchanged.

The configured scope is trades-only: historical quote reads report missing coverage, and trades are never converted into quotes. Live quotes use genuine native observations. Older unique quotes/options/VX and other deferred history remain preserved in the original Scylla volume. This is not a claim of complete file equivalence for every dormant historical query.

An independent D: restore copied the genuine December 23 MBP-1/definition archives and original receipts, verified their bytes, relocated relative publications and ran the same shared storage startup: **1,255 matching historical/streamed trades**, usable quote, zero database resolutions. Original archives were not modified.

After Scylla stopped, the rebuilt main package independently loaded the actual ESH7 configuration in **0.956 seconds**. Historical, streamed and repeat reads returned identical **434,481 trades** across UTC midnight; query work took **0.477 seconds** combined. Database resolutions and provider requests were **zero**. These are storage startup/query timings, not a strategy or financial lifecycle timing claim.

## Normal seed preparation

Read-only inspection found normal PostgreSQL seed coverage ended December 18. The isolated IN04 history was not a substitute for the normal indicator tables. Existing local one-minute DBN data was decoded once into binary `IFMOHL01` records without inventing trades or serializing each record as JSON.

The offline preparation tool selects **actual ESH7 records throughout the lookback**, matching the normal native historical request; it does not mix ESZ6 rollover prices into ESH7-qualified seeds. It uses the reviewed calendar, existing `HistoricalMinuteSeedBarFactory`, existing source version and normal missing-only writer. Daily permits quiet minutes according to that existing recipe; intraday windows require their actual minutes.

All **240 requested bars** (48 each for Daily, FourHours, OneHour, FifteenMinutes and FiveMinutes) passed validation with no blocked windows. Read-only comparison found 40 existing selections and 200 missing selections. A binary backup preceded application. The normal `StoreQualifiedIndicatorSeedBarsAsync` writer inserted only those 200 missing rows using its existing `ON CONFLICT DO NOTHING` behavior. All 240 requested selections requalified afterward. Fingerprints for **all 1,245 original ESH7 seed rows** remained unchanged; the table now has 1,445 ESH7 seed rows. No financial tables or business ID sequences were changed.

## Rotation, latest observations and history

Qualification found native source epochs change at every 16 MiB segment rotation. A single configured epoch could not support normal recording. The minimal fix separates immutable binary archival from a bounded latest-observed read projection.

The projection retains at most 64 trades and one quote per scope, 32 scopes, and bounded segment fingerprints. It uses original event/receive times and identities rather than random epoch filename order. Normal rotation/restart and trusted native ES rollover observations can update the projection without requiring a historical DBN file for every new value date. A new physical generation invalidates an old quote until a fresh quote arrives; ordinary same-generation segment rotation does not.

Observed records **never advance verified historical coverage**. Bounded historical/as-of/aggregate reads remain restricted to prepared coverage and fail explicitly for gaps. Source-admitted replay reads retain their captured applied-ordinal barrier, including equal-timestamp records. Startup rebuilds only the data projection; no ITI workflow or strategy replay was added.

The raw consumer retains original MessagePack bytes, persists before acknowledgment and reports projection/history status separately. File-mode ingestion is ordered. Conflicting bytes and malformed observations remain explicit failures. A configurable **5 GiB free-space floor** rejects new destination writes before exhaustion without deleting files; an already durable duplicate needs no new allocation. The existing native spool/retention behavior remains, including preserving source data on handoff failure. This does not promise unlimited archive capacity or introduce automatic deletion.

## Qualification and promotion

| Qualification | Result |
|---|---|
| Storage reader/owner/rotation/rollover tests | 40/40 passed |
| Binary destination/configuration tests | 10/10 passed |
| Backtesting applied-prefix, resident execution/reuse tests | 12/12 passed, no skips |
| Offline SDK inspector/converter tests | 6/6 passed |
| Acquisition regression | 18/18 passed, offline/mocked |
| Main API / Manager builds | Passed, zero warnings and errors |
| Main native package | Passed; four existing Rust warnings; matching DLL/PDB package checks |
| Ordinary VS Code preparation | Both children pinned to files; no applications launched |
| Independent root restore / Scylla-stopped startup | Passed |

Main/candidate branch history differs substantially, so no branch-wide merge was performed. **71 explicit source/configuration paths** were promoted after checking their unchanged main baselines; the launcher strict-mode fix was then promoted separately. Existing source and packages were copied and hash-verified before replacement. Main's Git HEAD was not changed, and unrelated source/research changes were not swept into promotion. Backtesting's legacy replay host explicitly retains its own configuration instead of inheriting the workstation file document; the current resident snapshot runner remains independent.

Evidence: `D:/IFM/Backtesting/ScyllaFileReplacement/SF06-Qualification`, especially:

- `scylla-retirement-receipt.json`, `scylla-stopped-file-startup.json`, `normal-vscode-handoff-receipt.json`.
- `restore-copy-proof.json`, `relocated-publication-verify.json`, `coverage-and-restore-assessment.json`.
- `seed-readonly-v2/preparation-receipt.json`, `seed-applied-v1/preparation-receipt.json`, `normal-seed-preservation-receipt.json`.
- `source-promotion-receipt.json`, `native-package-publication.json`, `source-rollback-v1/`, `package-rollback-v1/`.

## Preserved boundaries and next session

The cutover qualifies existing data **through December 31**. January 4 data does not yet exist in these prepared inputs. A later startup must qualify any genuinely missing new-session inputs or catch-up explicitly; this task does not claim Monday live startup/IN04 or financial lifecycle qualification. No paid catch-up is automatic. Existing research files, inputs and execution semantics remain independent and unchanged.

DR1/SB1/V33/V8/R24 and research baselines remain preserved. Native source spool/sequence owner paths remain preserved, along with retained source archives, API binary publications, PostgreSQL data and the original Scylla volume. [The retirement runbook](ScyllaDB-File-Replacement-SF06-Retirement-Runbook-v0.1.md) documents backup roots, finite capacity and rollback. Removing original volumes/data or legacy code remains separate work.

For rollback, restore a matching saved source/package/configuration set before any application launch, and explicitly restart the retained Scylla service only if needed. Keep newly prepared data; do not erase it to roll configuration back. Development activation, IN04 and full financial crash recovery remain deferred.
