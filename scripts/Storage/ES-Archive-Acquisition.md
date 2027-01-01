# ES archive acquisition

`EsArchiveAcquisition.py` plans file reuse, estimates missing data and acquires approved historical intervals. It reuses the existing Databento HTTP helper and original DBN readers. It does not start IFM, import a database, run a strategy or register an operating-system schedule. Development stays stopped and IN04 deferred. These commands do not authorize a paid download.

## Inputs and formats

- Select one exact ES outright symbol, such as `ESH6`, and its application contract, such as `ES20260320`. The tool checks that their expiry month/year agree.
- The default acquisition schema is `mbp-1`; `trades` and `definition` are also available. Existing MBP-10 can supply selected top-of-book or trade coverage; trades-only studies do not need quotes.
- Use either `--month YYYY-MM` or an explicit half-open UTC interval with `--start` and `--end`. UTC timestamps accept nanosecond fractions. Only completed historical intervals are accepted.
- Monthly acquisition splits missing intervals at UTC day boundaries. A month is a download cadence, not a requirement to acquire a whole month for research. UTC days are not exchange value dates.
- A month spanning rollover must be planned as explicit exact-contract ranges. Select the appropriate contract on each side of the chosen rollover boundary and retain definitions/mappings. The tool does not infer rollover dates or request every `ES.FUT` instrument.
- Raw observations stay in compressed binary `DBN.ZST` files. JSON is used only for cold request plans, acquisition receipts and manifests; it is not strategy hot-path serialization.

## Local planning and existing archives

Run from the candidate checkout. A local plan needs no API key, native validator, API server or database when selected receipts already contain sufficient verification evidence:

```powershell
python scripts/Storage/EsArchiveAcquisition.py plan --symbol ESH6 --contract ES20260320 --schema mbp-1 --start 2025-12-23T14:25:00Z --end 2025-12-23T14:25:02Z --root D:/IFM/MarketData/ES-Archives --manifest E:/IFM/.artifacts/es-orderflow-mbp1-20251223-authorized-v2/2025-12-23T1425-2105.mbp-1.dbn.zst.receipt.json
```

`--manifest` may be repeated. It accepts an acquisition receipt or an `IFM.ES.ArchiveManifest.v1` file containing a `receipts` array of relative or absolute receipt paths. The archive root is also searched for completed `*.publication.json` receipts. Selected files are checked against their saved length and SHA-256 during planning; repeated strategy runs use separately prepared resident inputs rather than invoking this tool.

Output identifies deterministic, non-overlapping `Reuse` selections and uncovered `missing` intervals. It does not overwrite source files, synthesize observations or treat a filename/header inventory as complete historical coverage. Missing or changed selected files stop the operation.

For a monthly plan:

```powershell
python scripts/Storage/EsArchiveAcquisition.py plan --symbol ESH6 --contract ES20260320 --month 2026-01 --root D:/IFM/MarketData/ES-Archives
```

## Offline record verification

The existing Rust SDK-based inspector is a local executable, not a provider client:

```powershell
E:/IFM/RustBuildCache/ScyllaSF02/debug/examples/inspect_es_archive.exe --capabilities
E:/IFM/RustBuildCache/ScyllaSF02/debug/examples/inspect_es_archive.exe E:/IFM/.artifacts/es-orderflow-mbp1-20251223-authorized-v2/2025-12-23T1425-2105.mbp-1.dbn.zst
```

Source: `TomasAI.IFM.Application.MarketData.Rust/examples/inspect_es_archive.rs`. The binary path above is the isolated candidate build location; a later deployment should supply its qualified local executable explicitly.

Pass that executable with `--validator` for `verify` or before acquiring missing intervals:

```powershell
python scripts/Storage/EsArchiveAcquisition.py verify --symbol ESH6 --contract ES20260320 --start 2025-12-23T14:25:00Z --end 2025-12-23T14:25:02Z --root D:/IFM/MarketData/ES-Archives --manifest E:/IFM/.artifacts/es-orderflow-mbp1-20251223-authorized-v2/2025-12-23T1425-2105.mbp-1.dbn.zst.receipt.json --validator E:/IFM/RustBuildCache/ScyllaSF02/debug/examples/inspect_es_archive.exe
```

The inspector reports actual schema, request bounds, mappings, identities and completed record decoding. Partial, unresolved, record-limited, schema-mismatched or truncated sources cannot be published as complete coverage. Validation does not prove that a market traded continuously, and an empty verified interval is distinct from a missing file.

## Estimates and acquisition

`estimate` examines only missing intervals. It may contact Databento using the existing `DATABENTO_API_KEY` environment variable, but does not request market-data downloads. If local coverage is complete, no provider request or credential access is needed. Never print the key or put it on the command line.

```powershell
python scripts/Storage/EsArchiveAcquisition.py estimate --symbol ESH6 --contract ES20260320 --month 2026-01 --root D:/IFM/MarketData/ES-Archives
```

The acquisition cost cap defaults to **US$0**. A nonzero estimate must stop until the user explicitly approves the exact scope and spending cap. Supplying a positive CLI cap is a capability for a separately approved operation; documentation or an earlier unrelated approval is not authority to spend.

For an explicitly requested acquisition restricted to zero estimated cost:

```powershell
python scripts/Storage/EsArchiveAcquisition.py acquire --symbol ESH6 --contract ES20260320 --month 2026-01 --root D:/IFM/MarketData/ES-Archives --approved-cost-cap-usd 0 --validator E:/IFM/RustBuildCache/ScyllaSF02/debug/examples/inspect_es_archive.exe
```

The root must be new/empty or already marked as this tool's acquisition root. Existing research/baseline directories are read-only inputs, not acquisition destinations. The tool locks one local root, refreshes reusable coverage, checks each fresh estimate and reserves the attempted cost before its data request. Completed files are published only after the native validator succeeds; provisional files are excluded from discovery.

The acquisition ledger retains attempted reservations across restarts. An unresolved paid attempt blocks blind retry, including overlapping requests with a different range. A lost response is not proof that no charge occurred. Reconcile it before another paid attempt. Validated/downloaded files can finish publication without redownloading; completed daily intervals are reused. This is resumable file publication, not a promise of HTTP byte-range resumption or automatic refund.

## Research independence and relocation

Research can select original files/manifests directly and prepare its existing memory-mapped inputs once. No application PostgreSQL catalog, Scylla, API startup or monthly job completion is required. New downloads never silently replace a frozen study's pinned inputs.

New publication receipts store paths relative to their receipt directory. Manifest receipt paths may also be relative, so the files and metadata can be copied together to another workstation. Legacy receipts may contain an absolute `Path`; if that path is unavailable, the tool checks for a same-named sibling file and still requires matching bytes/hash. When the original absolute path still exists but a relocated copy is intended, use an explicit copied receipt whose `Path` points to that sibling; retain the original receipt and source unchanged.

This CLI publishes files and metadata only. Normal application catalog binding, monthly OS scheduling, promotion to main and Scylla retirement remain separate tasks. Qualification results belong in the SF04 evidence document rather than this usage guide.
