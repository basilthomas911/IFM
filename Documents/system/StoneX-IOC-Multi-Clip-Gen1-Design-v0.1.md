# StoneX IOC multi-clip Gen1 — design draft

Revision: 0.1. Documentation only. Implementation and live execution are not authorized by this document. The user clarified the price rule as up to one ES point of adverse slippage; a breach stops new clips and closes any partial position.

Research selection update: the [selected research IOC policy revision 1.0](StoneX-Selected-Research-IOC-Execution-Policy-v1.0.md) now uses a 30-second entry window, 20-contract clips, full usable displayed size and 150–750 ms replenishment jitter centered near 300 ms, retaining the one-point adverse bound. Its research selection supersedes the two-second research assumption; this older future-executor draft and the current application's ordinary limit-order behavior are not deployed or changed by that selection.

## Selected scope

Gen1 uses event-driven CME ES MBP-1 best bid/ask prices and displayed quantities, together with the existing trade/reference inputs. Do not require or purchase MBP-10. Do not infer executable quantities at deeper prices from MBP-1. Preserve DR1/SB1/V33/V8/R24 and research baselines. Development stays stopped and IN04 deferred.

## Parent intent and two-second budget

One approved strategy submission creates one parent intent with an immutable identity, side, contract, approved maximum quantity and reserved internal margin budget. Reserve admission before handing the parent to the asynchronous execution owner so another workflow cannot create a duplicate entry. Child clips belong to that parent; they are not new strategy entries.

Start one monotonic two-second deadline when the execution owner accepts the parent, before its first clip. Queueing, pacing, submission and broker waiting consume that same budget. Do not reset the clock per clip or quote update. At the deadline stop new entry clips; broker reconciliation and protection of actual fills continue beyond it. This is a dispatch deadline, not a guarantee that every broker response or fill is known within two seconds.

Within the remaining budget, use a fresh MBP-1 observation to choose a marketable IOC limit and a conservative clip quantity bounded by remaining approved quantity, reserved capital, configured clip maximum and best-price participation. Submit one clip at a time. Its unfilled remainder cancels under IOC semantics; confirm StoneX's API mapping before implementation. Send another clip only after the preceding clip's final fill/cancel result is reconciled. Resume from broker results and fresh usable quotes with bounded pacing and attempts; do not use a busy-spin retry loop or resend on unchanged stale liquidity.

Stop entry attempts on complete fill, deadline, price-bound breach, risk revocation, stale/unusable quotes, urgent exit, or an ambiguous broker outcome. Rejection handling must be bounded and reason-specific, not blind repetition. Full completion is a goal within constraints, not a guarantee.

## One-point adverse price bound

Use the fresh captured executable price when the execution owner accepts the parent: ask for a buy and bid for a sell. Freeze that reference for the entire parent. The user explicitly selected up to one ES price point of adverse slippage, not a restriction on favorable price improvement. One ES point equals four 0.25-point ticks.

- Buy reference A: maximum permitted entry limit is A + 1.00. If the current ask exceeds A + 1.00 while the parent is executing, stop entry clips and request closure of all confirmed partial fills.
- Sell reference B: minimum permitted entry limit is B - 1.00. If the current bid falls below B - 1.00 while the parent is executing, stop entry clips and request closure of all confirmed partial fills.
- Equality is allowed: buy reference 7,400.00 permits an ask of 7,401.00; 7,401.25 breaches. Sell reference 7,400.00 permits a bid of 7,399.00; 7,398.75 breaches. Favorable moves do not breach this bound.

Price each clip at the fresh best ask/bid subject to this fixed outer bound; do not automatically sweep deeper prices or assume unseen depth. Never re-anchor the bound on retries. Check usable quotes before each clip and observe adverse breaches while waiting for a clip result. Latch a breach: a later favorable quote does not resume that parent. With no fills, terminate the entry intent; with fills, route an independent close request to the risk/execution owner. Reconcile unresolved entry clips and late fills without over-closing or reversing the account. An ambiguous clip remains reserved and blocks new entry until resolved.

This bound controls entry execution while the parent is active. After successful parent completion, normal strategy/risk protection governs the position; the one-point entry bound is not a new lifetime strategy stop. Reaching the two-second deadline alone stops further entry attempts and preserves protection of any partial position; it does not itself require flattening. A price breach explicitly does require closing partial exposure. Order limits bound entry fill prices, but cannot guarantee closing within one point or before a market gap. Urgent closure follows its separately approved exit policy rather than reusing the entry price ceiling/floor.

## Partial fills and financial ownership

Track unique parent/child IDs, requested quantity, cumulative confirmed fills, average fill price, outstanding/unknown quantity, canceled remainder and remaining parent quantity. Deduplicate callbacks. Broker fills determine the actual position; ticket acceptance alone does not. Never resend the original parent quantity after a partial fill. Do not release or reuse reservations merely because a local timer fired or a cancel request was sent.

Protect every confirmed partial position immediately through the existing financial/risk owner. Keep new strategy entries blocked while the parent remains unresolved or a position is open. Financial recording and broker updates remain asynchronous to the strategy hot path and retain required durability. Market-data evaluation uses cached state; this design adds no per-tick SQL, serialization or audit drain.

## Independent urgent exits

Risk reductions, strategy exits and the existing session flattener can interrupt entry clipping. Stop further additions, reconcile outstanding entry quantity, and account for late fills when determining the quantity still needing closure. Closing clips must not accidentally reverse the position. An entry deadline or entry price bound must not silently abandon an open position or limit the lifetime of its protection.

Urgent exits use a separately approved execution/escalation policy and report unresolved exposure explicitly; Gen1 does not invent unlimited market-order authority or a guaranteed exit price. Design exit price bounds, retry pacing, broker rejection/ambiguity handling and escalation before implementation. Full crash recovery remains deferred; do not claim these normal-runtime controls implement it.

## Focused qualification before implementation acceptance

Cover full/no/partial fills; several sequential clips; exact two-second boundary; delayed acceptance/cancel responses; duplicate or late fills; no overfill or reservation reuse; both directional price-bound examples including equality, favorable moves, breach while awaiting a result and a latched breach followed by recovery; stale/unchanged quotes; rejection and unknown outcomes; partial-position protection; urgent exit during clipping; late entry fills during closure; session flattening; and truthful incomplete-parent reporting. Verify rate/attempt bounds and no blocking database/audit work on the strategy hot path. Compare execution costs separately from frozen research results.

Related policy: [ES depth and future StoneX IOC execution](ES-Market-Data-Depth-and-StoneX-IOC-Policy-v1.0.md).
