# StoneX automatic monitoring qualification

Revision 1.0 — 2026-12-28. Candidate `C:\repos\ifm-integration-v24`. Development remains stopped; DR1/SB1/V33/V8 and research baselines remain preserved. Full crash recovery remains deferred.

## Passed controlled case

The normal resident RAM financial graph ran the same high-performance C# workflow, actual portfolio risk evaluator, execution actor, `EsDailyPaperOwner`, disk-backed StoneX emulator, PostgreSQL financial code and asynchronous audit. The test supplied synthetic source prices, executable quotes and logical time; it did not call reduction or closing submission methods directly.

Evidence root: `D:\IFM\Backtesting\StoneXAutomaticLifecycle\592f3683df67`.
Successful package: `package-v6`; run `eff7d104-ba7c-4256-b688-a009699d40e0`; output `case5/setup-output-v1`.

| Raw source row | Actual behavior | Remaining short contracts | Cash |
| --- | --- | ---: | ---: |
| 4 | Workflow submits opening; position gate reports TradeSubmissionPending | 0 | $250,000.00 |
| 5 | Opening fills at 5,992.50 | 15 | $249,967.15 |
| 7 | Adverse 6,010.50 observation latches buffered retention of fourteen; no close yet | 15 | $249,967.15 |
| 8 | Next observation automatically submits reduction of one | 15, reduction pending | $249,967.15 |
| 9 | Reduction fills at 6,010.75 | 14 | $249,052.46 |
| 10 | Favorable observation retains fourteen; no add-back | 14 | $249,052.46 |
| 11 | Real native downward extension triggers automatic remaining-quantity close | 14, close pending | $249,052.46 |
| 12 | Fourteen fill at 5,980.50 | 0 | **$257,421.80** |
| 13 | Financial state completes and opening-block flag clears | 0 | $257,421.80 |

The retained entry basis remains 5,992.50. The protection stop is 6,027.4562 before and after partial reduction, then follows the later downward extreme to 6,015. The actual exit is `PLAN.ES_DAILY.NATIVE_EXTENSION`, monitoring ordinal 9 / raw row 11, event nanoseconds `1793802608000000000`. It is not a session-timer or directly authored close.

There are exactly three filled orders: −15, +1 and +14, with no cancellations or remaining positions. Gross realized PnL is $7,487.50; modeled commissions are $65.70; net profit is **$7,421.80**. The profile retains provisional $1,450 broker margin, $2.19 per contract-side fees and one adverse tick per executed side; these are not confirmed StoneX account terms.

## Durability and timing

- PostgreSQL cash equals broker cash at $257,421.80; trial balance is balanced; capacity is released and the standing grant is retired.
- The actual actor evidence contains three committed reservations and three accepted submissions.
- All eight evaluation groups persist: 32 snapshots, 160 operator decisions and 32 finalizations, totaling 224 confirmed audit appends. Dropped, append-unconfirmed, delivery-unconfirmed and unjoined counts are zero; diagnostics are empty.
- Duplicate fill reconciliation leaves the selected portfolio's financial receipts and book transactions/journals unchanged. Ordinary audit events are deliberately excluded from that comparison and remain asynchronous.
- Final financial status is Flat, Drained, Joined and ReleaseQualified. The test host exits after normal disposal.
- Source replay plus material financial boundaries: **3.097 seconds**. Measured qualification including normal graph initialization, audit/export and disposal: **71.104 seconds**. Launch-to-result: **73.092 seconds**, within 120 seconds.

Audit recording is asynchronous. The explicit synthetic-case profile uses a 1 MiB transport bound, 384 MiB conservative queue-reservation bound and a sixty-second final audit-join budget within the overall 120-second limit. These are bounds, not allocated strategy working-set measurements. No global audit drain or SQL is added to market observation processing.

Current focused evidence: 41 data-derived configuration/projection regressions and six messaging-binding tests pass. The whole Worker unit-test project has a preexisting unrelated syntax error in `BacktestingNativeJournalOwnershipTests.cs`; the 41 cases ran through a focused project referencing the production Worker. No whole-suite pass is claimed.

Earlier failed attempts are retained. Their failures exposed incomplete profile propagation, a missing service-container scenario binding, synthetic detector threshold data, stale compiled policy declarations, a legacy one-contract financial-publication gate, an incorrect funding-unit check and undersized audit queue/join settings. All failed financial accounts remained untraded and flat. Hosts retained after audit timeout were stopped only after exact process identity, released broker ownership, zero financial obligations/capacity and completed audit readback were verified. Databases and ledger evidence remain intact.

## Limits and static review

This proves automatic reduction and a native strategy profit exit for the controlled Morning Bear DD1750 case. It does not qualify all four strategies' automatic StoneX lifecycles, live StoneX execution, fragmented real-broker fills, full crash recovery, normal-cache reentry after a completed trade, or the alternate legacy result/export routes. Nonzero SQL MTM was tested separately in the earlier direct PostgreSQL proof; this automatic monitor marks equity in RAM and does not post valuations for every market tick.

A subsequent static review found a current-cash cache comparison that can block a later trade after flat. That remains open and prevents a broad multi-trade readiness claim. See [quantity-assumption review](IFM-StoneX-Quantity-Assumption-Static-Review-v1.md). Ordinary recovery admission remains unchanged; the private one-use monitoring qualification entry grants no recovery receipt or Development activation.

Key evidence: `stonex-monitor-result.json`, `stonex-source-cuts.json`, `stonex-financial-evidence.json`, `stonex-audit-status.json`, `stonex-duplicate-financial-proof.json`, `workflow-results.json`, `stonex-calculation.json`, `case5/timing-readback.json`, regression TRX files and `protected-package-checks.json`. The latter verifies 252 V33 parent files and 256 V8 parent files with zero mismatches. DR1/SB1 were not build/edit targets.
