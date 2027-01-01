# StoneX quantity policy implementation and focused qualification

Revision 1.2 — 2026-12-28. Candidate: `C:\repos\ifm-integration-v24`, branch `codex/application-integration-v24`.

## Status and governing policy

The subsequent normal resident harness now qualifies automatic monitoring, a partial reduction and the Morning Bear native-extension close: fifteen → fourteen → flat, cash $257,421.80, all 32 snapshots/160 decisions persisted, normal retirement and joined disposal in 71.104 measured seconds (73.092 from launch). This is a controlled one-trade qualification, not multi-trade or Development readiness. [Automatic proof](IFM-StoneX-Automatic-Monitoring-Qualification-v1.md).

A static review then found a current-path initial-cash comparison that can block the next funded wave after flat, plus one-contract assumptions in alternate legacy result/reconciliation tools. These remain open; further tests are paused while the inventory is reviewed. [Static findings and next verification order](IFM-StoneX-Quantity-Assumption-Static-Review-v1.md).

The following paragraphs retain the earlier direct-proof scope and component history; the automatic proof above supersedes only their automatic-monitoring qualification gap.

The quantity-aware C# implementation now has a passing isolated PostgreSQL financial lifecycle for the explicit StoneX paper/emulator profile: fifteen contracts open, one reduces, fourteen close, then a new fourteen-contract trade opens and closes under the same grant and owner. A separate genuinely funded one-contract case passes. Development remains stopped and full crash recovery remains deferred. These controlled financial-path proofs do not qualify automatic paper-owner monitoring or strategy exits. Details: [PostgreSQL lifecycle qualification](IFM-StoneX-Postgres-Lifecycle-Qualification-v1.md).

The earlier five component groups passed 178 tests. The follow-up passes two PostgreSQL integration tests, reruns 72 financial component tests and passes all 37 tests in the current bridge/recovery test assembly. These counts overlap earlier evidence and must not be added as unique cases.

The governing inputs remain core financial principles revision 1.5 and broker rules revision 1.4, section 9. The existing research studies and DR1/SB1/V33/V8 remain preserved. The code does not change the four strategies' signals, stop calculations or entry selection.

`StoneX.Capped15.Buffered.v1` is an explicit opt-in engineering profile. Its $1,450 initial/maintenance margin and $2.19 commission per executed contract-side remain provisional assumptions, not a confirmed StoneX account quotation. The property's `IsQualifiedPaperPolicy` check recognizes these exact versioned constants; it does not certify broker terms or production readiness.

## Authority and quantity

The published portfolio now carries an optional `ContractCapitalPolicyVersion`. Legacy publications still require one contract; the recognized StoneX profile permits a published maximum from one through fifteen. The execution plan's explicit maximum and capital policy must match that publication. The manifest includes the nonlegacy policy identity. The durable standing grant records the actual funded quantity and the complete capital policy; a caller cannot obtain fifteen-contract authority by changing an order alone.

One strategy unit remains one readonly strategy/protection assessment. The financial owner selects the physical ES quantity, subject to the published cap, committed grant, cash, loss budget and every reserved scope. It retains one pending/open position, not fifteen independent positions. Both signs and `int.MinValue`/over-close boundaries retain guarded admission.

Per-contract entry funding is $15,000 allocation + $1,500 target buffer + $29.38 round-trip modeled costs = **$16,529.38**. Unconstrained sizing therefore gives three contracts at $50,000 and fifteen at $250,000. Existing published risk/notional limits may lower the actual quantity; this implementation does not silently increase those permissions. Sizing reduces the proposed count before submission when the captured limits support fewer contracts.

The standing grant remains bounded by its committed envelope. Profits do not automatically expand an existing three-contract grant to four contracts; that needs new financial authority/a replacement grant. This preserves actual financial ownership rather than minting additional reserved capital.

## Reduction and exits

Market observations use cached broker cash, actual remaining quantity and original entry price to mark equity in RAM. The warning level includes $15,000 allocation, $750 warning buffer and $14.69 remaining exit cost per contract. The retained count targets the $1,500 buffer after allowing for closing costs.

The reduction target latches on a warning and dispatches on a later source observation. A rebound cannot cancel it or increase its retained quantity; deterioration can reduce the retained target further. Only confirmed fills change actual quantity. One close may be pending, and an independent strategy/session full-close condition remains latched while that reduction completes. Only explicit uncommitted pre-admission results with no financial intent/broker identity can retry local close preparation after a bounded refresh delay. Accepted, refused, committed and unresolved broker outcomes cannot enter that retry path. No contracts are added back while a position remains open. No loss-triggered daily lock is introduced.

The matched StoneX close is an urgent market request with zero opening-capital demand. It is not held behind a price limit that would prevent a worsening-market reduction from filling. New entries retain the normal composed price envelope. Closing the remaining quantity is allowed after opening authority expires, subject to fresh matched-position evidence.

Normal-session flat-by is 15:45 America/New_York, or 12:45 on explicitly shortened sessions. The profile checks the snapshot's published shortened-session flag/deadline and uses a one-second release lead. New entries stop at release; clock-driven closure is independent of ITI arrival. Both long and short, Eastern daylight-saving changes and the early-session deadline have focused coverage. Timely fills still depend on available market execution; no guaranteed absence of liquidation is claimed for price gaps/outages. The selected schedule is earlier than the provisional 16:30 StoneX overnight transition.

## Financial accounting

The emulator and financial service composition must select the same explicit futures-variation cash model and StoneX costs. New StoneX fills cannot silently fall back to principal accounting. Futures principal is not exchanged: actual fees and realized price differences move cash.

A 15 → 14 → 0 close sequence retains the untouched fourteen-contract entry basis and original protection. Broker filled-unit counts are quantities, not booleans. Broker net debit limits remain prices per contract, rather than being multiplied by fifteen.

The accounting model records a matched realization containing the original valuation order, prior contract count and closed contract count. Partial realization clears only that share of existing MTM, with explicit cent rounding; the final close clears the remainder. The accepted financial event records the exact remaining unrealized amount and market-valuation watermark. Projection reuses those recorded effects and the original position key. Matched realizations retain the financial-revision fence, operation/hash idempotency and unique source receipts; broker counters are not compared with market-valuation counters. Ordinary and legacy context-null ordering is unchanged. Nullable append-only fields remain omitted from legacy canonical JSON. Explicit StoneX one-contract positions also retain original-position realization context.

StoneX postings also identify their active standing grant. Under the existing Portfolio transaction fence, the financial store verifies ownership and distinguishes spending inside that already-reserved capital from genuinely overdrawn cash. It adds the owned reserve back only for the overdrawn determination, consistent with existing within-grant admission. It does not credit cash, expand the grant or exempt unrelated obligations/holds. PostgreSQL now verifies that a realized loss inside the owned allocation leaves the book Active and permits a genuinely new funded wave after broker-flat and accounting completion; current cash sizes the new trade to fourteen contracts.

All SQL and durable broker handoff remain in the asynchronous financial owner/material posting path. Market-frame handling adds no SQL, snapshot encoding or hashing. Broker facts refresh the cached state; snapshots do not rewrite financial balances.

## Focused results

| Group | Passed | Coverage |
| --- | ---: | --- |
| Portfolio state, quantity, basis and posting models | 72 | Legacy admission; 15 → 14 → 0; forged flat/over-close; cash sizing; loss/scoped limits; monotone reductions; no loss day lock; original valuation key; proportional MTM; accepted-fact serialization; ET deadlines |
| Broker/emulator regressions and StoneX cases | 34 | Actual long/short fills, pending/open cap, 16-contract rejection, no add-back, overlapping-close rejection, fee/PnL agreement, disk-checkpoint reload at fourteen contracts, no reinterpretation of a legacy ledger |
| Snapshot risk | 17 | Existing allocation controls and all four controlled strategy fixtures using the new explicit funding recipe below the legacy $50,000 capital rule |
| Bridge and cash composition | 21 | Per-contract price mapping, urgent closes, partial/full close keys, expired-opening-grant close, legacy one-contract guard, explicit cash/cost agreement, refusal of principal fallback and narrowly bounded retries for pre-admission Busy/NotReady results |
| Reference publication/deployment | 34 | Explicit cap/policy binding, fifteen-contract bound, unknown-policy rejection, legacy payload compatibility and deployment controls |
| **Total, excluding the earlier duplicated 32-test baseline** | **178** | **All pass** |

In the actual emulator long/short examples, fifteen contracts open, one closes after a ten-point favorable reference-price move, and fourteen close after a twenty-point move. One-tick adverse execution on each side produces gross realized PnL **$14,125.00**, commissions **$65.70**, net **$14,059.30**, and cash **$264,059.30** from $250,000. The separate financial posting model produces those same totals. Reloading the disk checkpoint after the first reduction preserves fourteen contracts, entry basis and cash. This reload proof is not a full crash-recovery/restart qualification.

Evidence: `D:\IFM\Backtesting\StoneXPolicyImplementation\20261227-v2`, including TRX files, source snapshots, package checks, build logs and isolated paper ledger files. V33/V8 parent package manifests verified 252 + 256 files with zero mismatches. DR1/SB1 source checkouts were not targeted by edits/build output.

The existing SnapshotOperators test project refers to a missing historical `morning-bull-profit.expected.json`. The focused risk tests do not consume that oracle. Their command uses the recorded `focused-fixtures.targets` to omit only that missing copy item; no replacement oracle was fabricated. A stale controlled selection fixture was updated to supply the now-required Morning Bull logical entry cap of 6010.25 for DC6000/threshold10. Existing risk assertions were retained.

## Explicit activation requirements and remaining qualification

Activation is not automatic. Prepare a dedicated fresh paper account/book and ledger; publish the four-strategy portfolio with the explicit StoneX policy version and cap; bind the plan to the same version/cap; provide the explicit funding recipe's path/hash/publication reference; and publish matching composition/risk fees, one-tick-per-side slippage, margin and financial limits. The risk funding schedule is margin $1,450, fee reserve $4.38 and variation reserve $15,075 per contract; the financial owner reserves the equivalent $16,529.38 through its capital/buffer/cost components. Existing financial risk budgets remain effective.

The candidate paper owner currently permits this capital profile only with its explicit RAM source binding and variation accounting. No legacy development ledger, saved plan or active publication was changed. The default/null profile retains legacy behavior.

The PostgreSQL financial-path gate now passes: grant attribution, partial reduction, exact intermediate/final MTM projection rebuild, duplicate suppression and the next funded wave after flat. The controlled test explicitly drives the real buffered policy and financial close commands. Automatic `EsDailyPaperOwner` monitoring/dispatch, market-source publication and strategy/session-generated closes remain separate orchestration/activation checks. No current reference package or production deployment has been promoted by this change.

The StoneX emulator deliberately fills each matched order atomically only when the published quote has enough size. A one-contract reduction of a fifteen-contract position is supported and tested; fragmented real-broker fills of a single multi-contract order are not qualified here. Live StoneX integration, confirmed account rates, IBKR's separate new capital profile and full crash reconciliation remain separate work. Existing Recovery Pending restrictions remain; no strategy replay or new automatic crash rearm was introduced.

## Subsequent normal-path closure — 2026-12-28

Automatic monitoring and native exits pass in [the one-trade normal-harness proof](IFM-StoneX-Automatic-Monitoring-Qualification-v1.md). The [same-grant current-cash reentry proof](IFM-StoneX-Normal-Cache-Reentry-Qualification-v1.md) also passes: after the first loss, the next genuine wave sizes thirteen from $223,821.80 cash under the unchanged grant, then its native exit leaves $233,677.36, flat, reconciled and normally joined. Unsupported legacy routes are blocked; removal is required after acceptance under implementation-plan section 70. No live or Development activation is implied.
