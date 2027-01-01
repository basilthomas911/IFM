# StoneX current-cash and normal-harness reentry qualification

Revision 1.0 — 2026-12-28. Candidate `C:\repos\ifm-integration-v24`, branch `codex/application-integration-v24`. Development remains stopped. DR1/SB1/V33/V8 and research baselines remain preserved. Full crash recovery is deferred.

## Result and scope

The selected resident snapshot financial path passes a controlled two-trade Morning Bear case through the same C# workflow, portfolio risk evaluator, execution actor, paper owner, disk-backed StoneX emulator, PostgreSQL accounting and asynchronous audit. Source observations and executable quotes drive automatic reductions and closes; the test does not directly submit either action. Live StoneX, fragmented real-broker fills, Development activation and full crash recovery remain outside this qualification.

Evidence: `D:\IFM\Backtesting\StoneXNormalReentry\9637658ef737`. Successful package `package-v2`, input `case1/launch-v2`, result `case1/setup-output-v2/stonex-monitor-result.json`. Run `e4e3206b-4760-4c80-9998-2ee89b5c9189`; source epoch `fd1b4bf6-8a49-4805-8b7a-772ed5655480`.

## Production correction

The original grant's available cash is immutable preparation evidence, not current broker cash. The normal financial owner now publishes its already reconciled broker-cash cut after accounting and before releasing a flat position. The cache accessor reads memory only and requires the current grant, owner generation and broker ownership epoch.

Off-path financial preparation independently compares current broker cash with ledger cash, financial revision, authority epoch, reservations and the exact owned standing-grant encumbrance. Foreign, incomplete or inconsistent evidence remains rejected. Owned funding remains capped by the original grant. No broker call or SQL operation was added to strategy snapshot capture; financial authority and initial cash are not rewritten.

## Actual lifecycle

| Source row | Actual behavior | Position | Cash |
| --- | --- | ---: | ---: |
| 4–6 | Normal Pending handoff; opening fills at 5,992.50 | Short 15 | $249,967.15 |
| 7–9 | Warning, next-frame automatic reduction; one fills at 6,010.75 | Short 14 | $249,052.46 |
| 10–12 | DD1750 close; fourteen fill at 6,028.50 | Flat | $223,821.80 |
| 15 | Fresh wave passes all five operators; normal Pending handoff | Opening pending | $223,821.80 |
| 16–17 | Current cash sizes thirteen; opening fills at 6,020.50 | Short 13 | $223,793.33 |
| 18–20 | Native downward extension closes thirteen at 6,005.25 | Flat | **$233,677.36** |

Both entries use the same actual grant, financial owner generation and broker owner epoch, with distinct trade and protection identities. Pending/open gates block overlap; flat clears the position gate without a day lock. Exactly five uncancelled orders fill: −15, +1, +14, −13, +13. No position remains. The first loss is $26,178.20; the second trade gains $9,855.56, after unchanged provisional costs. Combined gross PnL is −$16,200.00 and commissions total $122.64. The observer reads in-memory broker cuts; it does not mutate protection or substitute captured authority.

## Durability and timing

- Two actual `RiskApproved` decisions; 20 source rows, 14 groups, 56 snapshots and 280 operator decisions.
- All 392 audit appends committed and 56 snapshots finalized. Dropped, unconfirmed, retained and unjoined append counts are zero; diagnostics are empty.
- Broker and PostgreSQL cash both equal $233,677.36 at financial revision 13. Trial-balance debits and credits both equal $286,147.64. Held, working and position capacity is zero; the standing grant is retired.
- Duplicate fill reconciliation leaves financial receipts, transactions and journals unchanged. The comparison excludes unrelated ordinary audit appends; no global audit drain is required before a trade.
- Completion is Flat, Drained, Joined and ReleaseQualified; the exact child exits normally. Independent agent review confirms the source cuts, financial equality, duplicate suppression and final audit evidence.
- Replay plus material financial boundaries: **4.876 seconds**. Full qualification including initialization, terminal audit/export and disposal: **96.819 seconds**. Launch-to-result: **98.574 seconds**, within 120 seconds. These are isolated harness measurements, not production latency.

## Focused checks and limitations

The focused suite passes **85/85** cases covering prepared configuration, actual funding-recipe projection, current-cash readback/sizing, unsupported legacy admission and NATS binding. The rebuilt regular RunHost passes another **5/5** actual constructor tests: **90 passing focused cases** overall. The full Worker test project was not run because it contains a pre-existing truncated `BacktestingNativeJournalOwnershipTests.cs`; the external focused project selects relevant real test sources and the production project reference.

Legacy producer/evaluator, setup, result/reconciliation and old-root tool entry points now reject explicit capital profiles or unsupported quantities before processing. The selected snapshot route and matched reductions remain available. Legacy code is blocked, not converted or removed.

The selected RAM package and regular RunHost build. RunHostV2 and old `SnapshotFinancialNormalRoot` tool changes retain source-only coverage: V2 imports overlays with hardcoded old repository binary paths; the old tool has no current build project. V2's five new constructor cases were not run. No V2/old-root StoneX package is qualified or activated. The selected resident path does not depend on these tools.

Initial regression failures came from invalid new test fixtures, corrected to existing valid schema-2 risk inputs without changing production rules. The first pure preflight found inherited configuration effectivity ending eight seconds after open; only the synthetic binding was extended to cover the second wave. Candidate expiry and freshness rules remain unchanged. Strengthened preflight requires two selections, two compositions and two expected missing-financial-authority outcomes before financial execution. Earlier logs and cold inputs remain preserved and were not financially launched.

V33/V8 parent manifests verify 252 + 256 files with zero mismatches; this is parent-package verification, not full baseline requalification. DR1/SB1 were not edit/build targets. Existing databases, broker records, research evidence and the unrelated retained recovery host remain untouched; this dedicated new account is flat and its child has exited.

## Legacy removal after acceptance

Mandatory removal of superseded legacy routes, registrations, adapters, tooling and configuration is tracked in [implementation-plan section 70](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#70-post-acceptance-legacy-route-and-code-removal). It follows completion and acceptance of the new implementation and intended entry points. This focused proof does not substitute for that acceptance, authorize Development startup or authorize historical-data deletion.
