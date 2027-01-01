# Research backtesting: broker margin and forced liquidation — minimal implementation plan

**Revision:** 0.2 — separate NLV from reservations, qualify candidate coverage early, freeze execution policy and count breach episodes, 27 December 2026.  
**Status:** Draft for review; implementation **0/5 tasks complete**.  
**Scope:** Offline Daily ES research, starting with IBKR Canada and StoneX capped at 15 concurrent contracts.  
**Boundary:** Documentation only. No application/research code, configuration, database, broker account or runtime changes; no tests or backtests are authorized by this document. Development and financial execution remain stopped. Preserve DR1/SB1/V33/V8, original research and all existing evidence. Full crash recovery, live deployment and StoneX above 15 contracts remain outside this plan.

**Previous revision:** [Exact revision 0.1 archive](Research-Broker-Margin-and-Forced-Liquidation-Minimal-Implementation-Plan-revision-0.1-archive.md), SHA-256 `5095102f645f65a5d28851d7480bb9bfe4e103dd6c6e65f8c989459bbaa2fc2e`.

**Revision 0.2 review closure:** All four clarifications are incorporated: section 4 separates NLV from reservations; BM01 and section 3.1 move candidate completeness ahead of monitor implementation; sections 3–4 require one fixed execution/re-entry policy and a no-action control; section 4.1 defines breach episodes and transition-only recording. BM01–BM05 remain the only five tasks. The first scope uses fixed research profiles and declared full-position/full-fill liquidation; historical margin reconstruction and realistic partial-fill/depth simulation remain deferred.

## 1. Goal and preserved comparison

Determine whether compounded research accounts satisfy modeled broker funding rules and what forced liquidation changes in trades, risk and after-tax returns. Positive equity alone is not survival proof. No real-account equivalence is claimed from public schedules or trade-print fills.

Keep the four selected strategies and their entry/exit rules unchanged: Morning Bull ExpSeed050, Morning Bear DD1750 with its current first-extension exit, Afternoon Bull Fade, and Afternoon Bear Extension. Do not adopt the rejected Morning Bear entry-ATR exit experiment or introduce a daily-loss stop.

Retain the selected study assumptions:

| Input | Initial scope |
|---|---|
| Capital and tax | US$50,000 each; flat 26.5% of positive annual net profit, paid at each November30; Year2 compounds after-tax cash. This remains a USD cash-tax assumption, not a tax-return calculation. |
| Internal allocation | IBKR: 1× applicable modeled initial margin. StoneX: $15,000 per contract, distinct from actual broker requirements; maximum 15. |
| Costs | Existing IBKR fixed $2.24/side and explicitly provisional StoneX $2.19/side; one adverse ES tick per executed side. Liquidation-specific charges are additional only when applicable and configured. |
| Source and eligibility | December2024–November2026 raw ticks and prepared causal context; preserve 499-session corpus, 482 comparable sessions and 17 legacy exclusions. |

References: [core principles 1.4](IFM-Core-Financial-Principles-v1.md), [broker rules 1.3](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md), [frozen raw research](D:/IFM/Backtesting/Research/broker-compounding-raw-2024-26-v1/final-acceptance.json), [flat-tax study](D:/IFM/Backtesting/Research/broker-compounding-flat-tax-265-2024-26-v1/final-acceptance.json), [current complete results](D:/IFM/Backtesting/Research/broker-compounding-flat-tax-265-2024-26-v1/metrics-trading-v2/report.md), and [daily-risk audit](D:/IFM/Backtesting/Research/broker-compounding-flat-tax-265-2024-26-v1/daily-risk-v1/report.md). Earlier studies explicitly omit broker liquidation; do not relabel them as margin-qualified.

## 2. Five tasks, in dependency order

| Task | Minimum delivery | Completion gate |
|---|---|---|
| **BM01 — Freeze broker/execution profiles** | Pin exact research source/package and data identity once. Perform the bounded candidate-completeness check in section 3.1 before BM02. Define two fixed versioned profiles, explicitly selecting full-position/full-fill liquidation, response timing, same-observation priority, costs and post-liquidation lock/re-entry. Separate confirmed facts, modeling assumptions and missing account terms. | Candidate reuse is proven or the exact existing replay dependency is identified and qualified within this scope before BM02. Every consumed profile field and policy choice is explicit; no missing value silently becomes zero or a different broker's rule. Existing baseline receipts remain intact. |
| **BM02 — Add the in-memory margin monitor** | Before accepting an opening/increase, apply internal allocation, broker initial requirement, working commitments, costs and position cap. During exposure, update eligible equity and applicable maintenance/liquidation thresholds on relevant market, fill, fee and margin/calendar events. | Correct admission and breach state on small deterministic cases; no SQL, network, JSON/hash or history reload in the per-observation path. |
| **BM03 — Add forced liquidation to the existing research execution path** | Latch a stable risk-reducing close, cancel conflicting working entries where required, simulate its causal execution and fees, and keep exposure blocked until resolved. Reuse normal research fill/account arithmetic and exit coordination. | A breach does not invent an instantaneous fill, duplicate a strategy close, reverse the position or disappear after a rebound. Exposure/cash reflect actual modeled fills. |
| **BM04 — Replay both broker cases chronologically** | Reuse the source/candidate route qualified in BM01 and prepared data. Apply margin/fill outcomes, then recalculate subsequent entry admission, quantity, cash and annual tax. Run the same two periods for IBKR and StoneX cap15. | Deterministic repeat and no-action control equivalence pass: no rejection, resize, forced close or other admission/execution effect in that control. Changed entries/exits/capacity have causal evidence. Missing execution outcomes remain unresolved rather than counted as success. |
| **BM05 — Publish the comparison and limits** | Preserve every current results column; add margin/liquidation diagnostics and an event ledger. Independently check accounting, quantities, events and risk metrics. | Exact source/profile inputs, focused checks, complete results and limitations recorded in a new isolated research output directory. No prior artifact overwritten. |

Dependencies: **BM01 → BM02 → BM03 → BM04 → BM05**. No new UI, database schema, production risk framework, broker connection or full application lifecycle is required.

## 3. Small profile contract; no guessed live behavior

Each profile supplies only the fields consumed: account/program identity, instrument/side/currency, effective dates and timezone/calendar, quantity limits, initial and maintenance requirements, any separate liquidation test, equity/mark definition, working-order holds, fee rules, breach comparison, action/release policy and execution latency/slippage. Scheduled transitions use replay time. Profile preparation/validation happens once; runtime uses typed in-memory values.

For this first implementation, use fixed, versioned modeled margin amounts plus explicitly scheduled regime transitions. No historical margin feed/reconstruction or runtime broker query is required. BM01 must record actual values for response delay, fee rounding, strict/inclusive threshold comparisons, cutoff/timezone and post-liquidation lock/re-entry before a run; no runtime default or result-driven choice fills an omission. Both profiles use **full remaining-position liquidation with full modeled fills** initially. This is a declared research simplification, not a claim that every real broker action closes everything or fills at once.

**IBKR Canada:** the currently published intraday ES references are $23,606.89 initial and $18,060.70 maintenance per contract. Capture applicable overnight long/short terms and the actual session transition as well. Label the fixed-current modeled terms; never call them reconstructed historical margins. IBKR permits liquidation during a maintenance deficit, but does not publish a universal deterministic contract-selection algorithm. The initial scenario closes the full remaining single-strategy position as the explicit simulation policy above; it must not claim to reproduce IBKR's exact discretionary sizing/timing.

**StoneX cap15:** keep the internal $15,000 allocation separate from its published reduced-day-margin program. Its public retail procedure describes NLV divided by initial margin, a 5% trigger and a $500 account threshold for non-micro accounts, and applicable liquidation charges. Record the exact denominator, aggregate-quantity treatment, thresholds and cutoff for the chosen profile. Do not substitute internal allocation for that initial-margin denominator or assume ordinary maintenance margin equals discounted entry margin. Written corporate-account terms are still unavailable. An initial public-retail scenario can use explicitly frozen, labeled assumptions for missing inputs; actual corporate-account claims remain blocked until those terms are confirmed.

StoneX public pages describe differing session cutoffs and different fees for distinct liquidation circumstances. BM01 must choose and cite one coherent program or label a modeled scenario; it must not blend the most favorable fragments. No next margin tier or allowance above 15 is assumed.

Official references, checked 27 December2026: [IBKR Canadian-resident schedule](https://www.interactivebrokers.com/en/trading/margin-futures-fops.php?ex=us&hm=ca&pm=0&rgt=0&rsk=1&rst=080804090401), [IBKR maintenance/liquidation guidance](https://www.interactivebrokers.com/support/faq/content/happens-if-futures-positions-no-711839306), [StoneX retail schedule/procedures](https://futures.stonex.com/day-trading-margins), [StoneX pricing/liquidation FAQ](https://www.stonex.com/en-us/trading/pricing-and-margins/), and [StoneX account-specific requirements](https://www.stonex.com/en-us/business/futures/margins/).

### 3.1 BM01 candidate-completeness check and bounded fallback

Before building the margin monitor, inspect how the saved 438 pre-capacity opportunities were generated. Establish that each proposal and its eligibility inputs were available causally and did not depend on a future accepted exit or the old account's busy/flat state. Run one small later-authorized fixture in which an early forced close frees capacity before the old close; confirm the chosen route exposes the next independently eligible opportunity, preserves per-wave attempt rules, and remains busy if that close is delayed. Previously rejected/consumed attempts must not become an invented same-wave retry.

Record a short source mapping and a pass/fail decision. If cached candidates are incomplete, identify the exact already-existing strategy replay owner, its required inputs and minimal adapter change. Qualify that route in BM01 before BM02; do not defer discovery to the two-year run. If no bounded existing route is available, report that concrete dependency as a blocker to this narrow implementation rather than silently building another strategy engine or expanding the harness. Original exit/outcome fields may be independent comparison evidence, never inputs that decide runtime eligibility. This adds no work package, preparation rebuild or retraining requirement.

## 4. Minimal runtime behavior

Use one small broker-risk monitor beside the current research strategy/execution path. Do not write a second strategy or financial engine. Internal allocation controls requested size; broker admission may reduce that request to the largest whole quantity that satisfies all constraints, or reject it with an explicit reason. Keep the single-position block, per-wave attempt rules and StoneX cap. Open exposure below initial but above its applicable maintenance/liquidation threshold must not be closed solely for being below initial.

For the declared isolated USD cash-only model, keep the following quantities separate:

| Quantity | Meaning |
|---|---|
| `C` | Cash after actual modeled fees, realized P&L and tax/capital cash movements have been posted once. |
| `U` | Signed unrealized P&L on the remaining actual modeled fill/basis, using the selected broker-mark proxy. Do not include P&L already realized in `C`. |
| `NLV = C + U` | Broker-style net liquidation value in this simple scope. A reservation, internal allocation or collateral requirement does not automatically subtract from NLV. Posted charges are already in `C`. |
| Initial available funds | Eligible NLV less applicable opening/increase requirements and distinct unposted cost/working commitments, once. Internal allocation and broker initial margin are both constraints; overlapping collateral is not added twice. Reuse the shared-collateral rule in core FP-02/broker rules section 4.1 where applicable. |
| Maintenance headroom | Eligible NLV minus the current broker maintenance requirement for actual exposure, not NLV minus initial margin or all IFM reservations. A separately specified StoneX liquidation ratio uses its exact profile denominator. |

For example, `C = $50,000` and `U = -$1,000` gives NLV `$49,000`; a `$15,000` internal hold does not turn it into `$34,000` NLV. Reserving an unpaid fee affects available funds; when the fee is posted to cash, remove/replace its matching hold without subtracting it twice. Working commitments remain relevant to admission and cancellation even when they do not themselves reduce NLV. This example selects no new fee or reserve value.

Broker-risk NLV is not the tax-neutralized performance curve, and the legacy half-round-trip-cost reporting mark must not silently become its definition. Margin is collateral, not a notional purchase or a second expense. Broader collateral eligibility/FX models remain outside this cash-only scope.

Pin one consistent fill/mark convention in BM01. If one-tick slippage is embedded in modeled fills, report it but do not deduct it again as separate expense. Pass the actual modeled entry fill and locked facts into the unchanged protection calculations, with cost-covered floors using their declared price/cost basis. If this differs from the old SeparateCost convention, first produce a matched fill/valuation control with margin enforcement disabled; compare the margin-enabled result against that control so fill-model effects and margin effects are visible separately.

**No-action equivalence** means the enabled monitor causes no rejected/resized entry, forced liquidation, changed execution timing or account-lock/admission effect. Merely seeing no maintenance breach is insufficient: an initial-margin rejection or quantity reduction is itself a material difference. Compare exact trades, fills, quantities, fees and balances against the same execution control when all such constraints are inactive; identify actual policy effects separately when they are active.

Preserve source order. BM01 freezes the event tie-break using this sequence: apply already-due fill/fee and scheduled-requirement facts in their declared causal order, update the mark/NLV, evaluate broker risk and normal strategy exits, resolve their close arbitration once, then consider any new entry. Recheck after financial changes without waiting for another price tick. A newly coincident broker breach and strategy exit creates one close with both causes recorded and the broker-risk cause taking priority for the modeled action/charges. If a close is already accepted/pending, adopt or coordinate that exact remaining close under the frozen profile instead of dispatching another full-size sell. No hindsight repricing, reversal or double closing is permitted.

A pending close keeps the entry block and required commitments. The initial full-fill/full-position policy does not add realistic partial fills or depth; if an unexpected partial result is received, record its true remaining quantity/requirements and retain/block if the minimal profile cannot continue. It cannot claim flatness. Realistic partial-fill/depth behavior remains deferred and unqualified.

A forced close fills only at an eligible subsequent observation after the configured response delay, with adverse slippage/charges once. Zero configured delay still cannot use hindsight to fill before detection. Preserve stop gaps, unfavorable prices and possible negative equity; never clamp losses to the trigger or zero. No eligible price before EOF means unresolved exposure and an incomplete case, not a fabricated close. Post-liquidation entry blocking/release follows the selected profile, including any modeled account lock; a zero position alone cannot clear pending orders or costs.

BM01 must freeze the actual post-liquidation release rule: what confirms close/cost/order resolution, whether the account remains locked, and when any lock may clear. A later eligible entry is possible only after those facts and the selected policy allow it. No automatic next-tick re-entry, discretionary live-broker grace period or outcome-dependent choice is assumed. The same frozen timing/re-entry choices apply to the enabled case and its relevant control.

### 4.1 Breach episodes and bounded recording

Start one breach episode on the transition from compliant to deficient under the selected threshold. Give it a stable research identity and retain the same episode/close while subsequent observations remain deficient or its latched liquidation is pending. A rebound does not erase the close or create another request. End the episode only on the profile's confirmed resolution, such as the required filled close and resolved conflicting work; any continuing account lock remains separately visible.

Count episodes, not deficient ticks. Maintenance and other threshold causes during the same unresolved episode are attached to that episode, with distinct causes available in diagnostics. A later resolved-then-new deficit can start another episode. Log only episode/action/state transitions and necessary identity-bound fill/cost outcomes. Update current/minimum headroom and observation counters in RAM; do not serialize or persist a diagnostic row, hash, close request or SQL record on every tick. A persistent deficit spanning many observations must produce one episode and one coordinated close, not an expanding event queue.

## 5. Replay and focused checks

Reuse immutable market/history/context inputs; no repeated six-month preparation or training. BM04 uses the causal source/candidate route already qualified in BM01, not only the 428 accepted trades. It must not reopen the source-route decision by silently falling back to a larger implementation. Never import future exit outcomes as runtime decisions or invent a same-wave retry.

Before a new two-year comparison, run only these small focused cases:

1. Entry funding boundary including fees/working holds; internal allocation and actual broker margin differ; StoneX contract16 is refused. A reservation leaves NLV unchanged, and posting the reserved fee changes cash/removes its hold exactly once.
2. Below initial but above maintenance stays open; an actual maintenance/separate liquidation breach triggers the selected response.
3. Margin increase or session cutoff triggers reassessment without a price change; tax/fee changes update next admission and equity correctly.
4. Delayed/gapped liquidation, a rebound after latching, and strategy-close coincidence produce one close and correct costs. A persistent deficit produces one episode, bounded transition records and no repeated submission; lock/re-entry follows the frozen rule.
5. Unfilled or missing terminal-price outcomes remain blocked/unresolved; an unexpected partial result records the true remaining exposure and stops/retains if the minimal full-fill profile cannot continue it. No invented flatness, order reversal or lost remainder; full partial-fill/depth simulation is not required for this first scope.
6. Reuse BM01's candidate-completeness fixture. Forced closure changes later capacity/quantity without overlap or stale entry replay; a genuinely no-action enabled run matches its exact execution control. Initial-margin rejection/resize without a maintenance breach is reported as a policy effect, not a failed no-action equivalence claim.

Hand-check opening, marked, closing and post-tax balances, margin/headroom and operation quantities. Reuse existing arithmetic/source proofs. These checks do not authorize production recovery or require a new broad failure-injection framework.

## 6. Results and acceptance

Retain all current columns: tax paid, ending after-tax balance, annual/full-period return, last actual quantity, after-tax capacity, tax-inclusive cash DD/Sharpe, win rate, and trading-only DD dollars/percent/Sharpe. Add rejected-entry count, first breach and cause, breach-episode count, forced-close count/contracts, liquidation charges, minimum maintenance/trigger headroom, unresolved quantity and any zero/negative-equity event. If deficient-observation counts are included, label them separately; they are not breach or liquidation counts.

The event ledger records detection versus request/fill time, source row, account equity, requirement/profile version, original/remaining quantity, fees and final balance. Recalculate all subsequent sizing, tax and performance after any changed execution. Retain the difference between trading risk and tax cash flow.

Acceptance is **a reproducible broker-policy-aware research comparison under named assumptions**, not a guarantee of live survival. Broker margin facts still needing confirmation, trade-print execution proxies, absent depth/partial-fill models and any fixed-current-versus-historical assumptions remain explicit. Full live-equivalence claims require the corresponding account and execution evidence. Source changes and runs begin only under a later implementation instruction; this plan itself changes documentation only.
