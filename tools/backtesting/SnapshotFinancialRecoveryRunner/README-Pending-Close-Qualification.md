# Qualified isolated pending-close recovery

The second recovery completed the existing Morning Bull paper close through normal financial execution and accounting. It adopted the original closing order; it submitted no replacement or additional order and performed no strategy or native replay. Root observed exit zero in 6.136 seconds. This is recovery timing, not a successful fresh profit lifecycle or its 120-second qualification.

| Observed result | Value |
| --- | ---: |
| Original opening fill | 1 ES at 6002.25 |
| Existing closing fill | 1 ES at 6027.25 |
| Gross PnL / commissions / net PnL | $1,250 / $2 / $1,248 |
| Final cash | $101,248 |
| Broker position and capacity | Flat; all 38 capacity scopes zero |
| Standing grant and accounting | Grant retired; trial balance balanced |
| Recovery services | Normally joined |

The original lifecycle root `financial-lifecycle-9825e07b48ce4a2aa374d4e7e66d6de9` remains failed. The first recovery under `minimal-pending-recovery-v1` also remains failed: normal adoption advanced the broker fence to epoch 2, but ordinary Arm correctly rejected its retained pending close. Its records and immutable snapshot are preserved. The successful V2 recovery used a fresh explicit attempt, the current epoch-2/commit-10 ledger, and normal source revision 14 with the exact accepted closing hold. It does not rewrite either failed outcome.

## Implementation and ownership

The separate [recovery-only Core session](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/tools/backtesting/SnapshotFinancialRecoveryCore/EsDailyExecutionSession.cs) provides `StartExistingPendingCloseRecoveryAsync`. Normal recovery adoption fences and restores the existing lane, preserves its pending close, and leaves it disarmed. Only this explicit existing-close mode omits Arm. Ordinary startup and closing-recovery Arm checks remain unchanged. All opening APIs and the new-close submission API reject this mode. Normal callbacks, exposure refresh, fill accounting and grant retirement complete the existing order.

The [host](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/tools/backtesting/SnapshotFinancialRecoveryHost/RetainedFinancialExecutionOwner.cs) binds the exact durable proposal, immutable broker request, grant, account, contract, operation, decision, order and trade. It adopts the pending order without resubmitting it. The already-filled branch skips quote publication. The [source adapter](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/tools/backtesting/SnapshotFinancialRecoverySource/FinancialRecoveryOriginalQuote.cs) verifies original native ACK raw 10 / causal frame 20, then applies only the earliest genuine original quote, raw 11, at its actual availability. It does not claim that the failed workflow/audit frame drained and does not manufacture a tick quote or native acknowledgement.

The [failed-host exclusion helper](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/tools/backtesting/Invoke-IM04FailedPendingRecoveryExclusion.ps1) authenticated and excluded the retained first recovery process while confirming the original child/native/controller remained absent. The [four-owner proof](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v2/physical-exclusion-proof.json) preserves the original ledger, complete before/after database dumps, critical JSON and unchanged financial source counts. PostgreSQL and NATS stayed running for recovery. Physical operator exclusion is recorded separately from normal managed service join; no successful managed cleanup of a failed original process is invented.

This Core variant is packaged only with the isolated recovery runner. The sealed V7 application package and its development/production implementation were unchanged. DR1, SB1 and V33 remain preserved; Development stays stopped. Final private infrastructure shutdown is a separate root-owned action.

## Qualification evidence

- [26 focused host/source checks](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v2/checks-result-v3.json): exact existing close; changed, stale, duplicate, missing and foreign input rejection; already-filled flat coverage; source hash/row/time/ordinal/frame checks.
- [18 tracked Core checks](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v2/tracked-core-checks-result/result.json) and [independent repetition](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/independent-pending-core-model-checks-v2/result.json): normal Arm guard, normal adoption/disarming, retained hold, public API refusal and normal exposure hold release.
- [11 independent source-proof checks](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/independent-recovery-source-proof-negatives-v1/result.json); the exclusion helper additionally passed 19 negative guards and readonly preview.
- [Executed packet](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v2/final-v1/packet.json), [actual result](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v2/recovery-execution-v1/recovery-result.json), [durable financial readback](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v2/recovery-execution-v1/financial-readback.json), and [independent final verification](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/independent-recovery-final-verification-v1/verification.json).

## Scope and handoff

This qualifies one explicitly pinned isolated futures paper position and its exact existing pending close. It is not a general production recovery controller, strategy replay facility, arbitrary pending-order repair, or blind automatic restart. Reusing a packet after its broker epoch has advanced is rejected. Any further recovery requires a fresh authenticated financial snapshot and normal committed checkpoint, a new explicit attempt and proof excluding every prior physical submitter. An existing filled close must never be submitted or filled again.

The next gate is a fresh Morning Bull profit lifecycle on the corrected fast harness, within 120 seconds, using fresh trading state and the same independently declared inputs/oracle. This recovery alone does not accept that lifecycle, IM04, the loss case or the remaining milestones.
