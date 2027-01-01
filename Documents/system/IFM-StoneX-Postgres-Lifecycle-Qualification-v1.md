# StoneX PostgreSQL financial lifecycle qualification

Revision 1.0 — 2026-12-28. Candidate `C:\repos\ifm-integration-v24`, branch `codex/application-integration-v24`, base HEAD `9d002d5b56ec58fd5af4730391cb492cd82e1107` plus the existing candidate changes and corrections below. Development remains stopped; DR1/SB1/V33/V8 and research baselines remain preserved. Full crash recovery is deferred.

## Result and scope

Both PostgreSQL tests pass in `tests/stonex-postgres-attempt10.trx`. The main case completes in **7,893.51 ms**, using all five actual C# workflow operators, actual portfolio risk evaluator, command producer, single execution actor, acknowledged disk-backed StoneX emulator, asynchronous fill accounting and PostgreSQL event/financial stores.

Prepared source/policy inputs are explicitly synthetic. The test drives the real buffered policy and its next-observation reduction, then explicit financial close commands. This does not qualify automatic `EsDailyPaperOwner` monitoring/dispatch, physical historical/reference publication, strategy-generated exits, real-broker fragmented fills or full crash reconciliation/restart. Disk reload specifically verifies the remaining fourteen-contract position and entry basis, not a complete restart.

## Isolated infrastructure and evidence

Evidence root: `D:\IFM\Backtesting\StoneXPostgresLifecycle\036873d1db0b`.

- Dedicated `postgres:17.2-bookworm` container `ifm-stonex-pg-036873d1db0b`; volume `ifm-stonex-pgdata-036873d1db0b`.
- Bound only to `127.0.0.1:64082`; restart policy `no`.
- Source database `ifm_eventlog_bench_036873d1db0b_synthetic_host`.
- Independent initially empty projection database `ifm_eventlog_bench_1e865f15ca37_synthetic_host`.
- Owned database guards run before schema creation. Existing IFM databases are not reset or migrated.

The source events and all fourteen attempt ledgers are retained; none has an open position. The successful main ledger has five orders and ends flat. Credentials remain private in the local settings file. The successful projection database now contains evidence: a future rebuild needs a fresh explicitly owned target, not a reset of this target.

## Main trade sequence

Profile `StoneX.Capped15.Buffered.v1`: $250,000 initial cash; $15,000 allocation, $1,500 target buffer and $750 warning buffer per contract; provisional broker margin $1,450; $2.19 commission per contract-side and one adverse ES tick per executed side. These remain modeled terms, not a confirmed StoneX quotation.

| Action | Actual fill | Remaining short contracts | Broker cash |
| --- | ---: | ---: | ---: |
| Open 15 | 5,992.50 | 15 | $249,967.15 |
| Reduce 1 | 6,010.75 | 14 | $249,052.46 |
| Close remaining 14 | 6,013.00 | 0 | $234,671.80 |
| New wave: open 14 | 5,992.50 | 14 | $234,641.14 |
| Close 14 | 5,983.00 | 0 | $241,260.48 |

First trade net loss: **$15,328.20**. Second trade net profit: **$6,588.68**. Final cash: **$241,260.48**. PostgreSQL cash matches broker cash at each recorded phase.

An adverse quote of bid 6,010.25 / ask 6,010.50 marks the fifteen-contract position at **−$13,500**. The real buffered policy latches retention of fourteen and releases the one-contract reduction on the next observation. After the fill, PostgreSQL retains **−$12,600** MTM on the original position key; the fourteen remaining contracts preserve entry basis. Full close clears MTM to zero.

Opening remains blocked while a position is open. Once broker-flat and financial completion are confirmed, a new decision/wave opens fourteen contracts under the **same grant, owner generation and broker owner epoch**. There is no account reset, grant replacement or loss day lock. Unowned available cash may be negative while the standing grant remains reserved: owned capital remains spendable within the actual limits and the financial operating state remains Active. Reserved capital is not credited as cash.

## Durability and projection

The existing broker acknowledgment follows durable emulator operation/order/receipt persistence. Actor audit remains asynchronous: after each explicit off-path drain, PostgreSQL reservation and accepted-outcome records match the actual broker operation/order/trade identities. There are **five** such submission proofs. No pre-broker SQL audit barrier or per-market-frame SQL is added.

After the source writer drains and stops, thirteen financial source events containing ten accepted postings rebuild the selected book into the independent projection database. The proof verifies:

- Intermediate partial-realization MTM is exactly −$12,600 with the accepted market-valuation watermark.
- Transactions, journals, entries, balances, encumbrances, source receipts and valuations match exactly; only physical `created_transaction_id` metadata is excluded.
- The committed standing grant and Active operating state are restored.
- Duplicate projection leaves business rows unchanged; original source payload hashes remain unchanged.
- Duplicate fill reconciliation posts zero additional batches.

This replays financial facts, not strategy decisions or a full crash-recovery process.

## One-contract proof and corrections

A separate genuinely funded $20,000 StoneX book sizes normally to one contract and completes through the same financial path. Final cash is **$19,870.62**. Original nonzero MTM clears, the accepted realization records `(prior=1, closed=1)` and its original market watermark, and duplicate reconciliation posts nothing.

Two narrow application corrections were required:

1. Matched quantity realizations use the financial-revision fence and source-idempotency controls while preserving the market watermark. A broker counter is not treated as a market observation counter. Accepted facts record the watermark for exact projection; legacy context-null ordering is unchanged.
2. The explicit StoneX profile uses original-position realization context even when genuine funded sizing is one contract; legacy null-profile one-contract behavior is unchanged.

Test corrections addressed credential-key binding, canonical source/stage identities, actual sequence-ID allocation, fresh broker startup coverage, later observation times for unchanged broker cuts and completed five-minute cohort alignment. Earlier failed attempts remain retained. An incorrect test interceptor demanding PostgreSQL audit before broker dispatch was removed because the existing design persists that audit asynchronously; those intercepted attempts never reached the broker.

## Validation and preservation

| Check | Result |
| --- | --- |
| PostgreSQL main and one-contract cases | 2/2 pass |
| Financial quantity/basis/posting regression tests | 72/72 pass |
| Current bridge/recovery test assembly | 37/37 pass |
| V33 parent package manifest | 252 files, zero mismatches |
| V8 parent package manifest | 256 files, zero mismatches |
| Development processes at completion | None |
| Open positions across retained isolated ledgers | None |

Counts overlap previous evidence and are not a unique cumulative total. DR1/SB1 were not build/edit targets. No reference package or deployment was promoted.

Key evidence: `stonex-postgres-lifecycle.json`, `stonex-single-contract-accounting.json`, `tests/stonex-postgres-attempt10.trx`, `tests/financial-regression.trx`, `tests/bridge-regression.trx`, `protected-package-checks.json`, `all-paper-ledger-states.json` and `final-environment-check.json`. The local `run-qualified-tests.ps1` records invocation; keep its credentials dependency private and use a fresh owned projection target for any new rebuild.
