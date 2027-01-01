# Backtesting database results and optional export

Status: implementation and qualification in progress. This records the authorized scope; it does not declare acceptance.

Normal Save records a small typed run summary and references in the existing dedicated backtesting database. It must not materialize or serialize the full runtime view, duplicate snapshots/history, or create a result archive. Existing PostgreSQL audit events, processed operator explanations and financial journals remain authoritative in their respective owned run scopes.

Persist searchable run identity, generation, prepared profile/revision/session/date, source epoch, completion/audit/financial status and reference identifiers. Use compact MessagePack for additional typed metadata. Never store passwords or credential-bearing connection strings in result rows. Historical queries resolve only trusted owned source bindings and return explicit unavailable status if the original evidence cannot be read.

The existing eGui controls must load saved results through the database query path, preserving the original timestamps, explanations, reached operator prefix and independent financial close. Keep financial accounting under its existing owner; a backtesting summary is not another accounting authority.

File Export and Retry Export are separate explicit actions. Export failure must not undo a database Save, change execution outcome, or require strategy replay. Existing archives remain readable; optional export retains its bounded integrity checks.

Qualification gates:

- Focused PostgreSQL tests prove normal Save creates only a compact database record, is idempotent, rejects conflicting identity/content, and reloads after store/host reconstruction.
- No normal Save calls the file exporter or wire-materializes snapshots. All actually processed decisions through the terminal decision remain available through their existing audit records.
- Saved details and financial receipts use the normal eGui DTOs and actual recorded fill quantities, prices, fees and timestamps. Missing evidence is not invented.
- Register the previous completed November 9 result without replay when its existing verified metadata and source references are sufficient; preserve its original archive and failed attempts.
- Qualify two November 9 09:30–11:00 runs with byte-identical prepared inputs, fresh trading state and resident actor reuse. Verify open/close, financial durability, audit completion, database Save and reload. Ordinary qualification must not create export files.
- Preserve DR1/SB1/V33/V8 and research baselines. Development remains stopped. Full crash-recovery design and the future StoneX IOC slicer remain deferred.

## Database implementation checkpoint — 2026-12-29

Normal Save now writes compact MessagePack metadata to `ifm_backtest_control.backtesting_results.resident_result`. The immutable key is `(run_id, generation)`; an identical retry is idempotent and conflicting content is rejected. Snapshot bodies and processed decisions remain in the existing per-run PostgreSQL audit scope; financial journals remain under the financial owner. Save does not invoke the archive exporter.

The existing eGui controls have a read-only saved-result query route. Grid queries use compact derived facts, Details reads the selected original snapshot, and charts reuse resident prepared source data or load one selected immutable payload. The saved view cannot redirect or restart current financial actors. File Export and Retry Export are independent, optional actions for the retained current result; historical file export is deferred.

Focused store/save/export tests, PostgreSQL reload, actual recorded receipt projection and saved-display fixtures passed. The previous completed November 9 result was registered as `ImportedCompletedFileResult` with its original artifact reference, without reading archive parts or replaying the strategy. This is distinct from a new native database Save. Full UI qualification of the two fresh runs remains pending.
## Retained-run completion and binary audit scope — 2026-12-29

Both November 9 resident runs completed and were saved to PostgreSQL without optional file export. Run 1 Save took 91.0154 ms; retained Run 2 Save took 23.7713 ms and did not replay any strategy work. Independent financial/database readbacks and the two-run comparison passed. Both used the same 165,501 source observations and 37 resident actors, fresh $100,000 state, entry 7,469.50 and exit 7,510.25, with $2 total modeled fees and $2,035.50 net profit. This qualifies the database result Save; it does not qualify audit persistence performance.

The user subsequently authorized replacing new audit writes with single-pass binary buffers and asynchronous bulk persistence. The new versioned append-only audit source and derived binary/scalar read models are committed atomically in the owned PostgreSQL audit scope. Financial order/fill event sourcing remains under its existing owner. Existing JSON audit rows remain readable; new binary audit writes must not invoke JSON serialization, snapshot wire materialization, canonical rehashing, or the old per-event append/projection chain.

Qualification must use all 5,636 authentic recorded audit facts: 1,644 snapshots, 2,348 processed decisions and 1,644 finalizations. After immutable typed inputs are available in memory, encoding, bulk COPY, derived read-model writes and commit must complete within 60 seconds. Separately report legacy fixture loading, encoding, database COPY/merge/commit, batch counts/bytes and memory. Verify exact explanations, identity/order, missing-value and numeric representations, committed counts, retry/conflict behavior and decoder roundtrip. No strategy or financial replay is required to save the retained result or construct this focused audit-persistence qualification.

## Binary audit qualification

The new binary audit source and read models persisted all 5,636 authentic events in 6.394 seconds, including encoding, COPY, projection writes and commit. All 2,348 explanations read back exactly. See [ES Daily binary audit persistence](ES-Daily-Binary-Audit-Persistence-v1.md) for architecture, timings, compatibility and scope. The retained second run was saved without replay in 23.7713 ms; both resident financial runs passed. Development remains stopped.
