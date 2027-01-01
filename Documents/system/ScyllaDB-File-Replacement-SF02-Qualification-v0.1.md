# SF02 file-reader qualification

Revision: 0.1. Candidate source: `C:/repos/ifm-integration-v24`. Normal Development is stopped; IN04 remains deferred. No services, provider connections, downloads or financial execution were started. Main application source and DR1/SB1/V33/V8/R24 packages remain unchanged.

## Implemented boundary

- Reused native DBN/Zstandard decoding and source normalization for MBP-1 (schema1), MBP-10 (schema2) and original trades (schema4). Schema0 is MBO and is rejected. Legacy MBP-10-specific entry points retain strict schema2 behavior.
- Native FFI and standalone archive-window paths accept explicitly selected schemas. The new managed generic/native-file API can prepare original files without a replay epoch, API server, PostgreSQL catalog or Scylla.
- `NativeDbnRawArchiveLoader` selects explicit file descriptors with contract, instrument/publisher, schema, qualified coverage and byte length. It retains a read-only file handle while decoding, checks native source identity/order and merges selected disjoint coverage once. Mixed-instrument bulk files require explicit instrument-filtering admission. Overlapping trade or quote sources are rejected until explicitly partitioned by the caller; separate trade-only and quote-only selections may overlap.
- `PreparedRawArchiveReader` implements the existing futures read surface plus a small quote port. Preparation copies/validates once and builds an event-time trade index. `WithEvaluationCutoff` shares prepared immutable data, with no reload, hashing, JSON serialization or file access. Causal availability prevents late data leaking into earlier reads. Missing/partial coverage differs from a verified empty interval.
- Native clear-book actions withdraw the BBO even when old-looking price bytes are present. A late invalid/withdrawn quote invalidates usable state and cannot be ignored merely because its event time is older. This native withdrawal reports `Invalid`; explicitly supplied reset records report `Reset`. No old quote is resurrected until a qualifying newer book arrives.
- Optional published `TickIdBase` ranges map file ordinals to positive stable archive tick IDs. They are not provider sequences and do not prove equality with old Scylla IDs. Legacy tick-model methods require an explicit mapping; absent mappings throw rather than return invalid TickId0 models. Original raw trade reads do not require this mapping. SF04/SF05 must publish stable noncolliding ranges or use raw-reader ports for consumers that do not need persisted identities. Midnight ticks that cannot satisfy the existing legacy model validator are explicitly unsupported by that model; raw timestamps remain readable.
- Options reads are explicitly unsupported in this ES file scope. Write binding, normal startup and rolling-journal archival remain SF03/SF05 work. No hidden original database fallback is present in this reader.

## Focused checks

| Check | Result |
|---|---|
| Managed prepared-reader and physical-file-loader unit cases | 26/26 passed, zero failed; 52ms test execution in the reported run |
| Native historical decoder cases | 14/14 passed |
| Native standalone archive-window cases | 8/8 passed |
| Candidate native DLL build | Passed; isolated output only |
| Genuine MBP-1 file through native DLL -> file loader -> prepared reader | Passed |

Managed command: `dotnet test TomasAI.IFM.Application.Storage.UnitTests/TomasAI.IFM.Application.Storage.UnitTests.csproj --no-restore --filter "FullyQualifiedName~PreparedRawArchiveReaderTests|FullyQualifiedName~NativeDbnRawArchiveLoaderTests" --verbosity quiet`.

The managed cases cover load-once/repeated cutoff views, independent file access, repeated identical trades, latest64 and late arrivals, overnight/as-of/HLV reads, mapped tick validity, missing/empty/partial coverage, quote staleness/reset/invalidations, explicit mixed-instrument admission, wrong contract/mapping, memory admission, file length, cancellation and unsupported options. The native tests cover compressed inputs, original event/receive nanoseconds, duplicate multiplicity, metadata/schema mismatch including empty files, trade-only presence and clear-book withdrawal. This is focused storage qualification, not a new strategy/financial lifecycle claim.

## Genuine source check

Original file: `E:/IFM/.artifacts/es-orderflow-mbp1-20251223-authorized-v2/2025-12-23T1425-2105.mbp-1.dbn.zst`.

- Existing source size54,729,358 bytes; original acquisition receipt SHA256 `8e58514b6e76988cb50b64ea9956cc1aba4e5f7c8e11c0e429a084cf92250381` verified read-only.
- Original file request covers 2025-12-23 14:25–21:05 UTC, ESH6. Qualification selects **14:25:00–14:25:02 UTC only**, exact instrument42140878/publisher1, application contractES20260320.
- Final run returned538 normalized observations and66 original trade contributions. Repeat trade rows matched exactly; native sourceLoads=1 and preparedLoads=1. Mapped latest tick was valid.
- Cold qualification elapsed14.417seconds, excluding source-hash verification and build, including scanning the full compressed original file and preparing the selected two seconds. This is not full-session strategy runtime and not a benchmark of resident evaluation. Repeated queries used memory. Daily splitting/indexing and retention remain later tasks.
- Reproducible executable: `scripts/Storage/FileArchiveQualification`. It reads a pinned existing fixture and initializes only an offline native operation owner. No credentials or provider setup are used.

Isolated native DLL: `E:/IFM/RustBuildCache/ScyllaSF02/debug/ifm_market_data_native.dll`, 34,923,008bytes, SHA256 `9ddd41855fe2aab52197053e96a26ae49f5c4169d7ff2aa0fd05829a00e09ec0`. No frozen or Development runtime DLL was replaced.

## Status and limitations

SF02's file-reader slice is implemented and focused-qualified in the candidate. Existing MBP-10-specific application replay source/binding stays unchanged; SF05 must select the new raw file adapter rather than assume every old replay interface became generic. Source descriptors must come from verified acquisition/coverage records; decoding alone cannot prove provider completeness or manufacture missing quotes. Full-file hashes belong to acquisition/explicit verification, not each query.

SF01 source/available-file inventory is recorded in [SF01 inventory](ScyllaDB-File-Replacement-SF01-Inventory-v0.1.md). Unique Scylla contents remain unverified because Docker's Linux engine endpoint is unavailable. This is an open preservation gate before retirement, not a reason to synthesize data or start Development. No Scylla data or volumes were removed. Ad hoc research continues to read its explicit original/prepared files independently.

Subsequent status: Docker has now been restored and SF01 inventory revision0.2 records actual read-only database findings and preservation disposition. The unavailability statement above describes the SF02 qualification time. Potentially unique contents remain in `docker_scylla`; file/row equivalence and retirement remain later gates. See [SF03 qualification](ScyllaDB-File-Replacement-SF03-Qualification-v0.1.md).

Final preservation check recursively reread the259 unique `Path`/`Bytes`/`SHA256` references from the existing research freeze/completion receipts. All259 matched, with zero mismatches; the receipts and referenced files were not rewritten. Final repeated managed filter passed26/26, zero skipped, 53ms. Normal Development process inspection found no IFM/TomasAI application processes.
