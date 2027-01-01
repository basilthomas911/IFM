# SF05 normal ES file-store integration qualification

Revision: 0.1. Status: implemented and focused-qualified in isolated candidate `C:/repos/ifm-integration-v24`. Normal Development remains stopped and is not promoted. IN04 remains deferred. Governing scope: [replacement plan revision 0.3](ScyllaDB-File-Archive-Replacement-Minimal-Implementation-Plan-v0.1.md).

## Implemented behavior

Explicit `Storage:RawStore=FileArchive` and `TradingWorkload:Profile=EsOnly.v1` select the same [file-store composition](../../TomasAI.IFM.Application.Storage.Composition/FileArchiveStorageComposition.cs) in the API and managed/native Market Data backends. The ordinary `DbContextFactory` selects the resident file context; no raw Scylla connection, raw schema initializer or Scylla recovery probe is selected in that mode. PostgreSQL business, financial, derived-bar and seed ownership remains unchanged. Unconfigured storage retains the existing default until SF06 cutover.

The infrastructure startup service prepares explicitly selected files/scopes once, then re-admits retained binary batches before business startup. Preparation publishes all scopes atomically and can retry after failure. Repeated reads reuse immutable typed arrays; cutoff/admission views do not reload files, encode JSON, hash source contents or rebuild indexes. Source metadata and definition facts are cold configuration. Normal startup does not add a full market-file hash pass; SF04 publication or explicit verification owns it.

Definition proof binds the actual instrument/publisher/expiry to the canonical application contract. The proof file's retained bytes/digest are checked once during preparation. Definition fields are **reviewed import facts**, not facts independently decoded by the managed store: the extended offline SDK inspector supplies their actual values. Symbol suffixes alone are not expiry proof. Legacy tick queries require an explicit stable archive identity allocation; original DBN provider sequence/file ordinal is not represented as an original Scylla row ID. Live records retain their supplied original `TickDataId`.

The raw consumer writes the **original MessagePack batch bytes** to a flushed immutable binary publication, then admits its typed observations and acknowledges delivery. File-mode callbacks run serially to preserve the source ordinal prefix. Conflicting retries, damaged publications, incomplete pending files and unqualified scope/continuity fail explicitly. Native IFMRAW spool/retained archives from SF03 remain preserved independently: a remote source host need not share the API's disk. No financial event storage was redirected.

Historical coverage remains explicit. Live continuation requires the configured source epoch, next ordinal and observed start boundary matching the qualified archive-prefix end. Unknown epochs and missing intervals cannot fabricate coverage. Bounded reads reject uncovered time; latest reads can use the known prefix. Background persistence publishes changed read views; queries never trigger merging or full validation. This minimal implementation rebuilds a changed scope on background admission; full-day sustained ingest throughput and archive compaction are not claimed by this qualification.

File-mode indicator warmup can reuse existing PostgreSQL bars/seeds and file raw trades, but cannot silently fall back to a Databento historical download. Missing required input requires explicit preparation/catch-up. Dormant options, generic raw repositories, unsupported mutations and raw schema access fail explicitly rather than falling through to Scylla.

## Backtesting and independent research

The current resident snapshot route remains `BacktestingResidentHost` -> `BacktestingPreparedResidentLoader` -> `BacktestingTypedPreparedWorkflowRunner` -> `EsDailyTypedWorkflowSession`. It already consumes prepared file-backed inputs directly, without Scylla, and does not call the legacy `ReplayApplicationHost`. Focused tests qualified actual nonfinancial execution and prepare-once resident reuse without changing its strategy rules or enabling financial execution.

The separate replay raw facade now forbids Scylla fallback. Its two original-trade warmup methods retain the native applied-prefix reader. Other explicitly configured file reads capture the same source IDs, applied ordinals and primed-history prefix, preventing a later unconsumed record at an identical timestamp from leaking into a decision. Unknown source bindings and expired causal frames fail explicitly.

The legacy `DailyFutures.v1` RunHost and the new normal `FileArchive + EsOnly.v1` configuration are **not a qualified combined host configuration**. The native regression tests below qualify its reader/admission seams, not a full legacy host migration. That legacy restriction does not affect the current resident snapshot route. Ad hoc research continues to select original files/manifests without API startup, PostgreSQL or catalog registration.

## Qualification

Evidence root: `D:/IFM/Backtesting/ScyllaFileReplacement/SF05-Qualification-20270101`. Build/test logs are adjacent under `ScyllaFileReplacement/sf05-*.log`.

| Check | Result |
|---|---|
| Storage owner and existing prepared/native-loader cases | 37/37 passed, zero skipped; 373 ms (11 new owner cases plus 26 existing reader cases) |
| Binary destination and normal backend composition | 6/6 passed, zero skipped; approximately 1 second |
| Replay exact-prefix/quote/admission plus current resident execution/reuse | 12/12 passed, zero skipped; approximately 2 seconds |
| Offline native inspector | 5/5 passed, including actual definition-field extraction |
| SF04 acquisition regression | 18/18 passed, 0.476 seconds, mocked/offline |
| API Core / native Market Data host builds | Both passed, zero warnings and errors |
| Genuine shared normal storage startup host | Passed; 15.2335 seconds cold startup/preparation |
| Genuine historical reads, stream, repeat, latest and quote | Passed; 0.2068 seconds combined query time |
| Frozen reference verification | 259 size/SHA-256 checks; zero mismatches |
| Provider requests, downloads, spend | 0, 0, US$0 |

The backtesting test project's build retained pre-existing generated MessagePack resolver warnings (CS0436) and an unrelated xUnit2031 warning, using a command-local `TreatWarningsAsErrors=false`; no warning policy/source suppression was added. Final selected tests all ran without skips using the explicitly built native replay artifacts. API Core/native host builds passed the normal warning policy.

### Genuine isolated host

[Qualification host source](../../scripts/Storage/FileStoreStartupQualification/Program.cs) calls the exact shared normal storage registration and hosted startup. It registers **no API business host, provider, database connection or financial owner**. Its database resolver throws on every access. The existing Scylla container was neither stopped nor changed; Scylla/PostgreSQL are unavailable to this isolated host by construction.

Command:

```powershell
dotnet run --project scripts/Storage/FileStoreStartupQualification/FileStoreStartupQualification.csproj -- `
  E:\IFM\RustBuildCache\ScyllaSF02\debug\ifm_market_data_native.dll `
  E:\IFM\.artifacts\es-orderflow-mbp1-20251223-authorized-v2 `
  D:\IFM\Backtesting\ScyllaFileReplacement\SF05-Qualification-20270101\genuine-normal-file-startup.json
```

The host loads the existing 54,729,358-byte ESH6 MBP-1 archive, covering December 23, 2025 14:25–21:05 UTC. Its original SHA-256 is explicitly verified by the qualification tool before startup. The source's existing complete SDK inspection reports 2,789,061 records. The actual definition supplies instrument `42140878`, publisher `1`, expiration `1774013400000000000` and application contract `ES20260320`; see `actual-esh6-definition.json`.

The first five-minute historical window returned **1,255 original trades**, the streaming method returned the same count, and the resident repeat matched field-for-field. Latest mapped tick and genuine quote lookup passed. Database resolutions were **zero**. The qualification-only tick identity range is explicit and does not claim the original Scylla IDs. These timings describe raw-file preparation/queries, **not a full strategy or financial lifecycle execution**.

## Configuration and SF06 handoff

Set `Storage:FileArchive:NativeLibraryPath`, absolute `RootDirectory`, bounded `PreparationBudgetSeconds`/`MaximumPreparedRecords`, and explicit `Scopes`/`Sources`. Scope fields include contract, value date and half-open UTC nanosecond session bounds. Source fields include relative file path, bytes, schema, actual instrument/publisher, selected coverage and reviewed definition proof. Use SF04 acquisition results/receipts to select pinned original sources; acquisition does not automatically alter an application's selected inputs. [The qualification host](../../scripts/Storage/FileStoreStartupQualification/Program.cs) contains a complete working historical configuration.

For a qualified live continuation, also set `InitialCoverageEndNs`, `AllowLiveContinuation`, `LiveContinuationSourceEpoch`, `LiveContinuationNextOrdinal` and `LiveContinuationStartNs`. These must come from actual captured source/catch-up evidence, not inferred dates or a guessed epoch. Root-relative paths remain relocatable. The API's binary destination is `RootDirectory/raw-batches`; source spool/retained roots remain separate. `MaximumStartupBatches` bounds startup admission and reports excess rather than silently dropping history.

**SF06 remains:** qualify actual required current-session coverage and source boundaries; select/promote workstation roots/configuration; verify restore/root relocation and capacity/retention for both source archives and API batch publications; verify no remaining active Scylla consumers; then perform controlled service cutover with rollback. Application catalog discovery/admission can reuse the existing configuration store; no new PostgreSQL archive discovery table or automatic catalog import was introduced by this slice. Preserve potentially unique Scylla data and original volumes. Service/volume deletion, paid backfills, Development activation and IN04 are not authorized here.

No main application source/defaults, frozen packages, research baseline or existing database/broker data were modified. Development and financial execution stayed stopped throughout qualification. Full financial crash recovery remains deferred.


## SF06 amendment

[SF06](ScyllaDB-File-Replacement-SF06-Qualification-v0.1.md) supersedes the live-continuation/default handoff described above. Normal segment rotation and restart now update a bounded latest-observed projection without extending verified history or requiring one static epoch. Main defaults and the ordinary VS Code handoff select files; Scylla is stopped with its volume preserved. The original SF05 measurements remain historical qualification evidence.
