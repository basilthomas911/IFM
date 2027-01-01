# ES Daily binary audit persistence

Status: implemented and qualified in the isolated v11 timing candidate. Two genuine November 9 Morning Bull profit runs completed through the backtesting UI, resident financial owner and single actor, and were saved to PostgreSQL. Development remains stopped. Paper admission was separately checked against the existing two close-recovery cuts; full crash recovery and live broker activation remain deferred.

## Runtime path

The strategy supplies immutable typed group references to a bounded observer queue and returns without waiting for persistence. A single asynchronous writer captures only the actual processed decision prefix. Runtime audit does not invoke the legacy wire materializer, JSON serialization, snapshot hashing or the per-event append/projector chain. An unbound binary writer reports unavailable recording; it does not fall back to JSON.

The writer coalesces up to 16 compatible groups, bounded by retained-byte reservations. Original runtime identities, exact explanations, numeric evidence and handoff observations are retained. It encodes source records into a reusable pooled buffer with a 32 MiB limit. Shared Guard/history/configuration facts use immutable references rather than repeated per-event serialization. Small query projections are derived separately from these facts.

PostgreSQL binary COPY stages the batch. Immutable audit source records, shared facts and derived snapshot/decision rows commit atomically under the existing owned transaction and access-observation hooks. Only a confirmed complete transaction advances committed/finalized counters. Timeout, uncertain commitment and shutdown remain explicit diagnostics. Orders, fills and financial journals remain with their existing financial owner.

The asynchronous owner publishes cumulative `CommittedBatches`, `EncodedBytes`, `EncodeMilliseconds`, `DatabaseMilliseconds` and `ActiveWriteMilliseconds` only after a complete confirmed batch. `ActiveWriteMilliseconds` starts before typed audit capture and ends after transaction confirmation; it excludes time waiting for the next source group. It includes I/O await and is not a CPU measurement. Encoding and database-await counters are narrower portions of that work. Queue idle and unconfirmed batches do not advance these counters. The same values pass through the public audit status and the saved MessagePack metadata without changing existing constructor contracts.

## Storage and reads

`strategy_audit_binary.source_event_v1` is the append-only source for the new audit format. Its derived tables support scalar grid queries and typed binary Details. The format discriminator is `EsDaily.BinaryAudit.MessagePack.v1`. Existing JSON audit records remain readable and unchanged. New binary writes use neither JSON payloads nor JSONB projections.

Saved-result metadata remains in `ifm_backtest_control.backtesting_results.resident_result` and references the appropriate audit format. Database Save is independent of optional file export. Binary file export is currently unsupported and explicitly guarded so it cannot call the legacy JSON exporter. Legacy-format exports remain available.

Binary serialization is not a canonical content-hash format: unordered map traversal can differ after reconstruction. Readback qualification compares exact semantic facts and explanations. A retry of the same immutable encoded content is idempotent; conflicting source content is rejected.

## Qualification on 2026-12-29

The authentic November 9 fixture contains 1,644 snapshots, 2,348 processed decisions and 1,644 finalizations: **5,636 source events**. The original database was read-only. Writes went to a new isolated benchmark database; neither strategy evaluation nor financial execution was replayed.

| Measured work | Time |
| --- | ---: |
| Binary encoding | 1.050 s |
| Owned database COPY/merge/commit await | 5.340 s |
| Combined encode, COPY, projections and commit | **6.394 s** |
| Separate cold loading/decoding of the existing legacy fixture | 21.647 s |

The write test used 26 batches and encoded 191,975,005 bytes. All 2,348 explanations read back exactly. Duplicate and conflicting-retry tests passed. Full entry snapshot, Guard/history/configuration, five decision/check payloads and final aggregate compared without semantic differences. Shared UI readback preserved original identities, exact Morning Bull explanations and actual order/close correlation.

These timings qualify the in-memory-input audit persistence target of 60 seconds. They are not a full financial morning replay benchmark or a PostgreSQL server-CPU measurement.

The real compiled Core sink also passed an asynchronous sink-to-PostgreSQL smoke check: one audit-only group committed 12 events in 728 ms with zero legacy JSON calls, drops or unconfirmed appends. The authentic 5,636-event scope remained unchanged.

The retained second November 9 run was saved without replay in 23.7713 ms. Both prior resident financial lifecycles and the fresh-state/reused-input comparison passed. The v9 host stopped normally after Save; v10 reused the same prepared input revision without starting a new strategy Run. DR1, SB1, V33, V8 and research baselines were preserved. Full crash recovery remains deferred.

## Actual v11 financial UI qualification

Both runs replayed the genuinely prepared **2026-11-09 09:30–11:00 ET** source with the financial owner enabled. They reused the loaded resident runtime and prepared inputs with fresh financial state. Run 1 is `a626fa2d-4e7b-497d-b8e5-35afd266b060` (generation 1); Run 2 is `9b90fef3-4cbd-4fe6-8908-3bf28898577e` (generation 2). Their source epochs are distinct.

| Observed measure | Run 1 | Run 2 |
| --- | ---: | ---: |
| Original trade ticks consumed | 165,501 | 165,501 |
| Audit snapshots / processed decisions / finalizations | 1,644 / 2,348 / 1,644 | 1,644 / 2,348 / 1,644 |
| Audit source events committed | 5,636 | 5,636 |
| Confirmed audit batches | 399 | 401 |
| Encoded audit bytes | 200,048,699 | 200,048,699 |
| Cumulative active audit work | **18.303 s** | **16.631 s** |
| Binary encoding within that work | 1.373 s | 0.736 s |
| Owned database await within that work | 16.665 s | 15.689 s |
| Inner source replay loop | 270.612 s | 231.057 s |
| Full accepted Run through financial join | 274.387 s | 234.130 s |
| Post-financial-join audit drain upper bound, observed at 2 s intervals | ≤2 s | ≤2 s |
| Database Save | 141.926 ms | 23.722 ms |
| Compact saved metadata size | 16,597 bytes | 17,926 bytes |
| File exports created | 0 | 0 |

The active audit durations are measured from confirmed live batch receipts, not inferred from the several-minute source replay. Audit runs concurrently with the source; these times must not be added to the replay or total Run duration. Both actual runs satisfy the **less-than-60-second active audit target**. Both had zero dropped/unconfirmed records and zero pending groups at completion. Audit completion and financial join appeared in the same two-second monitoring sample; this establishes the stated drain bound, not a sub-millisecond drain claim.

Read-only SQL decoded every actual source decision and checked all **2,348 exact explanations**, identities and scalar projections, plus all **1,644 actual terminal prefixes and final references** for each run. The selected Morning Bull UI contained 411 workflow rows and 1,115 processed operator records, with one separate independent Close row. Current and database-saved UI readback preserved the exact explanations, signal generation times, runtime GUIDs, Details/ATR values, normal ES bars and all 165,501 original trade ticks. The original runtime Risk Management decision linked the actual accepted opening and filled close; no synthetic exit pipeline was created.

Each run opened one ES contract at 7,469.50 and closed it at 7,510.25. The configured isolated paper profile charged $1 per side with no additional modeled slippage: gross PnL $2,037.50, fees $2, net PnL $2,035.50 and final cash $102,035.50 from $100,000. These are the observed application test-profile costs, not the separate research cost model or a confirmed broker quote. Financial readback confirmed flat/reconciled exposure, balanced journals, released capacity and retired grants. The second run began with fresh financial state.

For both new scopes, SQL found **zero legacy JSON audit rows** and **zero JSON/JSONB columns** in the binary audit schema. Normal Save stored compact MessagePack metadata in the dedicated control database; normal Store reload and the saved-result UI succeeded without file export or replay. Existing HTTP/UI query DTOs and explicit legacy-data reading remain separate cold boundaries; they do not introduce JSON encoding into the new audit write path.

Focused tests against the actual v11 Core and Control assemblies passed **22 tests**, including confirmed-only timing accumulation, no accumulation while idle, unchanged asynchronous strategy progression, timing retention through MessagePack reload and safe defaults when old records lack timing fields.

## Evidence

- `nov9-v11-final-qualification.json`
- `nov9-v11-qualification-summary.md`
- `binary-audit-actual-runs-readonly-v11/run1-monitor/proof.json`
- `binary-audit-actual-runs-readonly-v11/run2-monitor/proof.json`
- `binary-audit-actual-runs-readonly-v11/run1-sql-proof/proof.json`
- `binary-audit-actual-runs-readonly-v11/run2-sql-proof/proof.json`
- `binary-runtime-audit-timing-focused-v11/proof.json`
- `nov9-v11-run1-capture/capture.json`
- `nov9-v11-run2-capture/capture.json`
- `nov9-v11-run1-saved-readout/proof.json`
- `nov9-v11-run2-saved-readout/proof.json`
- `nov9-v11-run1-financial-proof.json`
- `nov9-v11-run2-financial-proof.json`

- `resident-binary-audit-benchmark-v3/actual-proof-v3/proof.json`
- `resident-binary-audit-roundtrip-readonly-v1/proof.json`
- `binary-audit-saved-reader-sql-v10/proof.json`
- `binary-runtime-audit-focused-v10/qualification-report.json`
- `binary-audit-ui-v10/qualification.json`
- `binary-audit-async-pg-smoke-v10/actual-proof.json`
- `snapshot-acceptance-package-manifest-v10-binary.json`
- `nov9-v9-two-resident-runs-proof.json`

Evidence paths are relative to `C:\Users\basil\Documents\Codex\2026-12-14\i-x20`. The package manifest records the final assembly and evidence pins. Existing loaded v9 package files were not overwritten.

The earlier v10 completion is recorded in `binary-audit-final-qualification-v10.json`; the actual v11 two-run completion is recorded in `nov9-v11-final-qualification.json`. The rebuilt backtesting host is Ready, and the retained second result was reopened through the existing shared eGui controls without replay. Two completed legacy scopes received a one-time derived-display backfill because their old JSON projection writer never invoked the compact metadata helper. Original event counts, snapshot-hash columns and all financial records were preserved. The binary path does not use that legacy projection helper.
