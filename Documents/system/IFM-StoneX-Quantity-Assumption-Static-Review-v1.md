# StoneX quantity assumptions: static review

Revision 1.0 — 2026-12-28. Candidate `C:\repos\ifm-integration-v24`, branch `codex/application-integration-v24`. This review followed the request to inspect one-contract assumptions before further testing. Three agents reviewed the financial owner/cache, harness/authoring/result routes, and broker/accounting paths. No application edits or tests were performed during this review. Development remains stopped; DR1/SB1/V33/V8 are preserved. Full crash recovery remains deferred.

## Why the earlier process missed these assumptions

The direct PostgreSQL lifecycle exercised the actual risk evaluator, execution actor, producer, emulator and accounting, but supplied controlled captured authority. It did not exercise every normal publication/cache producer. Testing that proof first, then correcting each full-host startup failure, was insufficient preparation for quantity integration. The first new projection unit fixture also repeated an incorrect `USD` assumption instead of deriving `USD/contract` from the actual funding binding. The corrected fixture now uses the pinned recipe and production parser/binding.

The review should have mapped publication → saved setup → financial recipe → plan → standing grant → cached authority → logical candidate → physical sizing → broker fills → partial accounting → results before the financial runs.

## Current-path finding: next-wave funding can be blocked

**P1 — Initial grant cash is incorrectly used as a current-cash comparison.**

- `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyTypedNormalFinancialComposition.cs:188` passes `grant.AvailableCash` to the standing-grant readback comparison.
- `EsDailyStandingGrantFinancialReadback.cs:14` requires current ledger `GrossCash` to equal that supplied broker-cash argument.
- Fees and realized PnL change current cash. The comparison then fails and the cache returns ordinary unreserved funding instead of the independently verified owned-grant preparation.
- With the qualified case's $247,940.70 standing reserve and $257,421.80 closing cash, ordinary unreserved cash is $9,481.10, below the $16,529.38 needed for one StoneX contract. A subsequent valid wave can therefore be blocked despite the account and owned allocation having sufficient funds.

The fix must use a coherent current authoritative broker/financial cash cut, retain revision/epoch/hold ownership checks, and preserve the actual grant bound. It must not treat the reserve as new cash or increase authority. A focused normal-cache regression and a same-grant new-wave test are required after that fix. The earlier direct PostgreSQL reentry proof bypassed this cache. The automatic case qualifies one trade and retires; it does not prove normal-cache reentry. This finding is documented, **not fixed by this review**.

## Physical quantity checks in the selected resident route

No remaining erroneous physical-one-contract admission gate was found in the selected high-performance snapshot/RAM route after the preceding integration corrections. This is a bounded static review, not a proof over every repository entry point.

| Code or condition | Meaning |
| --- | --- |
| Snapshot candidate/risk `MaximumUnits == 1` | One logical strategy assessment. Financial sizing later selects physical contracts. |
| `EsDailyQuantityModel.SizeWithinAuthority` requires unit `GrossContracts == 1` | Per-contract input vector, scaled within genuine grant and scope limits. |
| Snapshot producer's default quantity one | Replaced by `SizeWithinAuthority` when the explicit capital profile is present. |
| Snapshot portfolio risk evaluator | Independently scales funding, fees, loss and exposures by absolute physical quantity. |
| One position slot, one pending/open net position | Required single-position ownership; fifteen contracts belong to that position. |
| One ES leg and ratio one | One futures instrument/strategy ratio, not one physical contract. |
| Null-profile cap one | Preserved legacy behavior. The explicit StoneX profile permits 1–15 contracts. |
| Fill accounting's single execution/commission pair | Atomic order-fill model, not quantity one. Fragmented real-broker fills remain unqualified. |

Current resident binding is `BacktestingPreparedRamNormalGraphCreator.Readback.cs:62`. The profile/cap is copied from the actual publication into the plan. Recipe/builder validation and cold financial publication now recognize the explicitly bound StoneX profile rather than silently widening legacy inputs.

## Alternate legacy routes still require exclusion or separate conversion

These were not used by the passing resident automatic case. They must not be described as quantity-qualified.

| Area | Remaining assumption and impact |
| --- | --- |
| `Worker/Results/ReplaySingleActorTradeSource.cs:54,72,81` | Requires filled count/absolute fill quantity one and at most one full close. It also decodes legacy risk input. RunHost/RunHostV2 still register this reader. |
| `Worker/Preparation/ReplayTradeRoundTripVerifier.cs:25,87` | Rejects exposure above one and requires opening fill quantity total one. Used by legacy result/reconciliation paths. |
| `tools/backtesting/SnapshotFinancialNormalRoot/FinancialRootFacade.CaseSetup.Readback.cs:31` | Builds a plan without copying capital profile/cap. |
| `tools/backtesting/SnapshotFinancialNormalRoot/FinancialPaperEofCompletion.cs:29` | Multiplies signed contract quantity by filled contract count. For orders −15, +1, +14 with filled counts 15, 1, 14, this incorrectly computes −28 rather than flat. |
| `Worker/Preparation/ReplayEsFundingPolicyPreflight.cs:36` | Legacy comparison equates a per-gross fee reserve with per-side commission; StoneX reserves $4.38 versus $2.19 per side. |
| Legacy non-snapshot producer/evaluator | Direction ±1 is used as physical quantity; does not provide the selected snapshot route's sizing behavior. |

The four-strategy editor also lacks an explicit broker/capital-cap selector; the selected resident path obtains that profile through backend financial setup. That is a configuration/UI integration gap, not a hidden execution cap.

Misleading terminology should be clarified separately: `OneContractCapacityExceeded` denotes an already-open position, recovery text says “single-contract/intent envelope” although validated StoneX quantities may exceed one, and risk tooltips describe the per-contract assessment without the later physical sizing. Do not globally replace numeric ones or rewrite historical events.

## Qualification retained and next verification order

The actual automatic Morning Bear case passed: source-only stimuli opened fifteen contracts, automatically reduced one, and automatically closed fourteen on the native extension. Cash ended at $257,421.80; all 32 snapshots and 160 operator decisions persisted, the trial balance balanced and ownership/capacity retired. Measured qualification time was 71.104 seconds; launch-to-result was 73.092 seconds. See [the automatic monitoring report](IFM-StoneX-Automatic-Monitoring-Qualification-v1.md).

That pass covers its declared one-trade scope. Next, address the current-cash cache issue as one coherent change, make unsupported legacy routes reject StoneX early or explicitly convert them if they remain required, and clarify misleading labels. Then run focused regressions and one normal resident same-grant reentry lifecycle. Further financial tests are paused for this review; no new crash-recovery design or implementation is implied.

Subsequent user direction: fix the cash-cache issue and block unsupported legacy routes now, then verify reentry through the normal harness. Once the new implementation is complete and accepted for use, **remove all superseded legacy routes and code** under [implementation-plan section 70](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#70-post-acceptance-legacy-route-and-code-removal). Temporary blocking does not establish permanent legacy support. Protected baselines, research and historical financial/broker evidence remain preserved; no deletion occurs before acceptance.

## Subsequent closure — 2026-12-28

The current-cash finding is corrected in the selected resident path and unsupported legacy entry points have admission guards. The normal same-grant proof passes: fifteen open, one automatically reduces, fourteen close for a loss, a fresh wave opens thirteen using reduced cash, then its native exit leaves $233,677.36, flat, reconciled and normally joined. Ninety focused checks pass. See [the qualification report](IFM-StoneX-Normal-Cache-Reentry-Qualification-v1.md) for exact evidence, timing and V2/old-tool source-only limits. Findings above retain their original review context; guarded legacy paths are not newly quantity-qualified.
