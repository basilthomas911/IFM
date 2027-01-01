# Current ES development execution restoration

Verified December 18, 2026 at approximately 12:10 Eastern. The Development single actor is Running and accepting submissions for **ES20270319**, selected by the normal on-the-run ES query. ES/Daily intake, all three market-data datasets and aggregate market operations are Green. API, native market data, eGui, Scheduler and Server Manager are running.

The user authorized updating the current contract. The broader hardcode-removal work remains deferred until preliminary application backtesting implementation is complete.

## Committed cutover

- Confirmed today's March session was unpinned before changing the assignment.
- Retired the old December grant through the existing qualified retirement owner: original event 16166971, financial revision 331. Broker fencing, terminal coverage, flat positions and ledger/broker cash reconciliation were enforced.
- Recovered only missing December 15–17 raw history. Independent UTC-day originals matched provider counts exactly at zero acquisition cost; original timestamps and duplicates were preserved. The previous non-midnight download/count mismatch remains rejected. Three historical sessions were committed through the ordinary inactive archive-repair owner. Existing six-month strategy history and guard calculation were reused.
- Published disabled source version 4, event 16168160, preserving all four strategy/risk definitions. The operational helper queried the current contract rather than embedding a March expiry constant.
- Installed the matching sidecar with fresh grant/owner identities before assignment. Normal preparation assigned source 4, issued the March grant, published enabled source 5 and assigned revision 5. The source saga remains an explicitly deferred preparation owner; actual session and funded-route receipts establish activation.
- The new grant is `8736615d-f8d3-41c7-b073-9652c855e751`; the financial head is revision 333. Its exact contract is March. Earlier publications, sessions, checkpoints, retirement and failed recovery attempts remain retained.

## Necessary infrastructure repairs

1. A Development-only effects deferral prevents the disabled preparation source from pinning the session before the existing single-actor owner installs its funded successor. Replay/coordinator behavior and the original constructor ABI remain intact. **31 focused checks passed.**
2. A registered qualified retirement owner and Development-only loopback operation permit audited retirement without enabling execution actors globally. Exact request/revision/epoch and canonical retry checks remain enforced. **10 endpoint checks and the DI check passed.**
3. Shared-lane startup now commits the existing grant-preparation transition using the previous grant's committed retirement proof, reloads the new checkpoint and then performs broker recovery. It does not discard the previous checkpoint or weaken the recovery normalizer. **Five regression cases passed**, including restart after a committed preparation and rejection of missing/foreign retirement or stale readback.

No strategy selection, risk formula or indicator formula was changed for this cutover. The historical archive import permission was limited to the exact repaired manifest and removed by restarting with the normal configuration before activation.

## Verification and boundaries

`GET /health/es-daily-execution` returned HTTP 200, Mode Running, acceptingSubmissions true, currentSession 2026-12-18, contract ES20270319 and failure null. `GET /api/market-data/operations-health` returned overall Green with successful ES/Daily intake.

Broker cash remains **$995,927.20**, positions were zero at verification, and the before/after ledger trial balances are balanced with all account amounts unchanged. Financial revision changes record retirement, fresh authority preparation and the replacement grant. No test order was submitted and no full backtesting lifecycle was executed.

Evidence is retained under `.artifacts/dev-restore/es-rollover-20261218-v1`, especially `current-contract-rollover-verified.json`, `financial-durability-verification.json`, the `prepared-stage-v2` owner requests/proofs and the before/after financial snapshots. Genuine original-history proofs are under `E:/IFM/.artifacts/dev-restore/es-rollover-20261218-v1/history-recovery`.

A transient original-input/cohort qualification warning occurred after startup and cleared automatically at approximately 12:13:56 Eastern. The final 12:16 check again verified Running/accepting submissions, Green ES/Daily intake and Green aggregate market operations. This observation is retained in `final-current-contract-readiness.json`; no input qualification guard was weakened.

DR1's 1,161 package files and 43 original sources, all 219 W01 captured sources, five frozen feature assemblies and the prepared backtest history remained unchanged in the final preservation audit. Full lifecycle tests remain stopped. Main's new infrastructure/recovery binaries require subsequent harness reference qualification; old candidate/SDK evidence must not be relabelled as qualification of these new binaries.
