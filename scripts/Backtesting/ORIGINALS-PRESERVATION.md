# Preserve joined Application originals

`Collect-BacktestingApplicationOriginals.py` is the supported, success-only collector for the existing isolated Backtesting profile. It preserves exact business evidence before a subsequent reset retires the run-owned stores. It never starts, stops, resets, repairs or acknowledges a run.

Run it only after the original `Verify-IFMBacktestingRun.ps1` report is **Passed**, the worker has actually joined, financial/subscription/required-projection reconciliation passed, and fully qualified terminal Results are present. It requires at least one fully closed trade. It is not the zero-trading technical collector, a full database backup or a full-day acceptance decision.

From the repository root, after the lifecycle owner verifies identity and available space:

```powershell
python scripts/Backtesting/Collect-BacktestingApplicationOriginals.py `
  --report E:/IFM/Backtesting/qualification/<original-passed-report>.json `
  --expected-run <exact-run-guid> `
  --output-directory E:/IFM/Backtesting/qualification/<new-archive-name> `
  --compression xz `
  --maximum-plain-bytes 274877906944 `
  --maximum-compressed-bytes 17179869184 `
  --maximum-originals-bytes 12884901888 `
  --maximum-file-bytes 8589934592 `
  --reserve-free-bytes 8589934592 `
  --physical-deadline-seconds 10800 `
  --statement-timeout-seconds 10500
```

The example declares ceilings, not expected sizes or a guarantee that a genuine day fits. Review the budgets and actual PostgreSQL/Docker/output-volume capacity before the run. Do not infer a genuine-day compression ratio from controlled data. Existing archive directories are never overwritten. No automatic fallback changes the output volume.

The default archive root is exactly `E:/IFM/Backtesting/qualification`. The only supported alternate is `--archive-root C:/repos/IFM/.test-results/backtesting-originals` with a new child `--output-directory` under that exact root. The run StateRoot remains `E:/IFM/Backtesting`; changing it is not supported by this version. Credentials, capabilities and resources are resolved from the actual fenced invocation and the repository's `Manage-BacktestingRunResources.py`, never supplied as command-line passwords or copied into the archive.

## Fences and finite limits

- Exact accepted run/generation/request/target identity, original evidence hashes, successful joined worker, and proven-absent original writers are mandatory before export.
- One restricted-principal `REPEATABLE READ READ ONLY` transaction exports original source, referenced command, exact projector state/outbox and financial evidence through the fixed owning fence. The source limit is 4,194,304. Terminal sentinel, section counts, payload/base64 lengths and SHA-256 values must agree.
- Default limits remain 4 GiB plain, 2 GiB compressed, 12 GiB copied originals, 8 GiB per file and an 8 GiB free-space reserve. Hard maxima remain 256 GiB plain, 128 GiB compressed, 32 GiB originals, 16 GiB per file, 64 GiB reserve and 32 MiB per JSONL record. The collector refuses insufficient declared disk allowance before copying.
- Default PostgreSQL export/verification time is 1,800 seconds; its hard maximum is 21,600 seconds. Statement timeout must be positive and below the physical budget. Original file copies have independent byte limits.
- Gzip remains the default. Optional XZ uses LZMA2 preset 1, a 4 MiB dictionary and CRC64. Independent decoding is bounded to a 64 MiB decoder budget and 1 MiB input/output chunks; this is not a total-process memory guarantee. Full original bytes and compressed bytes have separate SHA-256 domains.
- Results data, native/WAL/log evidence and actual emulator execution-price witnesses are preserved and checked. Immutable market archives are identified by their original hashes, not copied. Reconstructible Scylla raw projections are not archived; no Scylla stored-row parity is implied.

Inspect `original-artifacts-proof.json` and verify complete counts/hashes before declaring preservation successful. The collector's success means those originals were preserved; it does not itself authorize reset. The lifecycle owner must also confirm every reader has exited and retain the actual trading/acceptance result.

After a deliberate fresh same-input run is independently completed and preserved, use the file-only [accepted-results repeat comparison](ACCEPTED-RESULTS-REPEAT.md). Compare original reports plus their exact hash-bound Results data; a repeated report, package mismatch or equal aggregate P&L alone cannot satisfy the fresh same-binary repeat gate.

## Failed, stopped or partial runs

Generic Failed/Stopped export is **not implemented** here. A failed, stopped, unjoined, fallback-Results or NoTrade report must not be relabeled Passed to invoke this collector. Hold reset/retirement and use a separately reviewed, authenticated diagnostic-preservation procedure for that exact original outcome. Preserve the original report, worker/completion and partial Results, logs/WAL/emulator evidence, exact owner identities and the source cutoff. Any scoped database capture must retain its real status, identity/fence/EOF proof and finite limits. If complete required diagnostics cannot be captured, keep the stores and report the blocker; do not infer reset safety.

If this collector fails after creating its archive directory, it retains partial output and writes `preservation-failed.partial.json` with `ResetSafe=false`. Keep that failed attempt unchanged. Fix the actual cause and use a distinct new output directory. Do not reset merely because some files were copied.

## Local qualification

```powershell
python -m unittest scripts.Backtesting.tests.test_application_originals_streaming -v
```

These local/mock tests do not contact PostgreSQL, Docker, NATS or an Application controller. The original 21 qualified streaming/compression tests are retained; two additional tests verify repository-relative resource loading and actual success-validator rejection of Failed/Stopped before resource loading. A checked-in synthetic gzip fixture preserves the original v2 default bytes without importing qualification-directory code. Real retained-file-only revalidation is separate from a new database audit.


## Full operational-owner coverage (explicit opt-in)

The original selected-file mode does **not** archive the separate `mutable/owners/` recovery journals. A verified selected-file/PG archive must not be described as preserving every operational owner. Previously retired runs cannot acquire missing original receipt bytes retrospectively.

Before a full genuine attempt or a successor reset, explicitly add:

```powershell
  --include-owned-durable-journals `
  --maximum-durable-files 4194304
```

The default durable-file limit is 384 and the hard maximum is 4,194,304. The opt-in preserves all regular files under the exact run-local owner directories defined by `BacktestingRunStoragePaths.Create`, including `.frt`/`.ort` fanout receipts and cursors, ordered ITI WAL/coverage/authority files, workflow journals and quiet-owner markers. It also preserves recognized native source-release receipts and pending native checkpoint sidecars. Missing owner directories are recorded as absent, not invented. Unknown owner roots, reparse points, symlinks, capability-like filenames, excessive directory depth/counts and changing inventories fail closed.

Individual files are streamed, hash-checked and copied with CreateNew semantics. Their descriptors are written to `durable-original-files.jsonl`, bounded to 4 GiB and 64 KiB per record, with a final count/inventory sentinel. The final proof references its bytes/SHA-256/count rather than materializing millions of descriptors in one JSON object. Canonical enumeration uses a disposable qualification-only SQLite sorting index on the explicitly selected archive volume, limited to 2 GiB disk and a 1 MiB page cache. Flat directories above 65,536 files are supported up to the declared overall file cap; no per-directory array is materialized. The local index is closed/removed after use and never contacts an Application database. Every source/copy hash is checked again, and a repeated bounded inventory verifies that no paths were added, removed or changed. This preserves original bytes; it does not decode each operational journal's business semantics.

The existing combined original-byte budget covers selected **and** durable files. The free-space precheck additionally allows for measured destination filesystem allocation units, a conservative per-file metadata allocation and the bounded descriptor manifest, plus the 2 GiB sorting-index ceiling, maximum compressed PG export and reserve. This is a finite preflight allowance, not a prediction of live runtime growth. The mutable StateRoot, Docker data volume and output volume are never moved automatically.

For the predeclared genuine day, a reviewed C-drive ceiling example is `--maximum-plain-bytes 274877906944 --maximum-compressed-bytes 68719476736 --maximum-originals-bytes 34359738368 --maximum-file-bytes 17179869184 --reserve-free-bytes 8589934592 --physical-deadline-seconds 21600 --statement-timeout-seconds 21000`, with the two full-owner switches above and the exact alternate archive root. Review actual joined file counts/bytes and current free space before execution. Defaults remain unchanged. No stopped, failed, unjoined, NoTrade or fallback-Results run is admitted by this mode.

Local full-owner qualification (no database/runtime calls):

```powershell
python -m unittest scripts.Backtesting.tests.test_application_originals_streaming scripts.Backtesting.tests.test_application_durable_originals -v
```
