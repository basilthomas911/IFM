# Research backtesting: broker margin and forced liquidation — minimal implementation plan

**Revision:** 0.1 — initial plan, 27 December 2026.  
**Status:** Draft for review; implementation **0/5 tasks complete**.  
**Scope:** Offline Daily ES research, starting with IBKR Canada and StoneX capped at 15 concurrent contracts.  
**Boundary:** Documentation only. No application/research code, configuration, database, broker account or runtime changes; no tests or backtests are authorized by this document. Development and financial execution remain stopped. Preserve DR1/SB1/V33/V8, original research and all existing evidence. Full crash recovery, live deployment and StoneX above 15 contracts remain outside this plan.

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
| **BM01 — Freeze broker/execution profiles** | Pin exact research source/package and data identity once. Define two versioned profiles with provenance, initial/maintenance/liquidation terms, marks, clocks, limits, order-cost treatment and fill assumptions. Separate confirmed public facts, selected modeling assumptions and missing account terms. | Every value needed by a scenario is explicit; no missing value silently becomes zero or a different broker's rule. Existing baseline receipts remain intact. |
| **BM02 — Add the in-memory margin monitor** | Before accepting an opening/increase, apply internal allocation, broker initial requirement, working commitments, costs and position cap. During exposure, update eligible equity and applicable maintenance/liquidation thresholds on relevant market, fill, fee and margin/calendar events. | Correct admission and breach state on small deterministic cases; no SQL, network, JSON/hash or history reload in the per-observation path. |
| **BM03 — Add forced liquidation to the existing research execution path** | Latch a stable risk-reducing close, cancel conflicting working entries where required, simulate its causal execution and fees, and keep exposure blocked until resolved. Reuse normal research fill/account arithmetic and exit coordination. | A breach does not invent an instantaneous fill, duplicate a strategy close, reverse the position or disappear after a rebound. Exposure/cash reflect actual modeled fills. |
| **BM04 — Replay both broker cases chronologically** | Reuse prepared data and the selected strategy runner. Apply margin/fill outcomes, then recalculate subsequent entry admission, quantity, cash and annual tax. Run the same two periods for IBKR and StoneX cap15. | Deterministic repeat and no-breach equivalence pass; changed entries/exits/capacity have causal evidence. Any missing execution outcome remains unresolved rather than counted as success. |
| **BM05 — Publish the comparison and limits** | Preserve every current results column; add margin/liquidation diagnostics and an event ledger. Independently check accounting, quantities, events and risk metrics. | Exact source/profile inputs, focused checks, complete results and limitations recorded in a new isolated research output directory. No prior artifact overwritten. |

Dependencies: **BM01 → BM02 → BM03 → BM04 → BM05**. No new UI, database schema, production risk framework, broker connection or full application lifecycle is required.

## 3. Small profile contract; no guessed live behavior

Each profile supplies only the fields consumed: account/program identity, instrument/side/currency, effective dates and timezone/calendar, quantity limits, initial and maintenance requirements, any separate liquidation test, equity/mark definition, working-order holds, fee rules, breach comparison, action/release policy and execution latency/slippage. Scheduled transitions use replay time. Profile preparation/validation happens once; runtime uses typed in-memory values.

**IBKR Canada:** the currently published intraday ES references are $23,606.89 initial and $18,060.70 maintenance per contract. Capture applicable overnight long/short terms and the actual session transition as well. Treat these as fixed-current modeled terms unless historical dated requirements are supplied; never label them reconstructed historical margins. IBKR permits liquidation during a maintenance deficit, but does not publish a universal deterministic contract-selection algorithm. The minimal first scenario may close the full single-strategy position as an explicitly declared simulation policy; it must not claim to reproduce IBKR's exact discretionary sizing/timing.

**StoneX cap15:** keep the internal $15,000 allocation separate from its published reduced-day-margin program. Its public retail procedure describes NLV divided by initial margin, a 5% trigger and a $500 account threshold for non-micro accounts, and applicable liquidation charges. Record the exact denominator, aggregate-quantity treatment, thresholds and cutoff for the chosen profile. Do not substitute internal allocation for that initial-margin denominator or assume ordinary maintenance margin equals discounted entry margin. Written corporate-account terms are still unavailable. An initial public-retail scenario can use explicitly frozen, labeled assumptions for missing inputs; actual corporate-account claims remain blocked until those terms are confirmed.

StoneX public pages describe differing session cutoffs and different fees for distinct liquidation circumstances. BM01 must choose and cite one coherent program or label a modeled scenario; it must not blend the most favorable fragments. No next margin tier or allowance above 15 is assumed.

Official references, checked 27 December2026: [IBKR Canadian-resident schedule](https://www.interactivebrokers.com/en/trading/margin-futures-fops.php?ex=us&hm=ca&pm=0&rgt=0&rsk=1&rst=080804090401), [IBKR maintenance/liquidation guidance](https://www.interactivebrokers.com/support/faq/content/happens-if-futures-positions-no-711839306), [StoneX retail schedule/procedures](https://futures.stonex.com/day-trading-margins), [StoneX pricing/liquidation FAQ](https://www.stonex.com/en-us/trading/pricing-and-margins/), and [StoneX account-specific requirements](https://www.stonex.com/en-us/business/futures/margins/).

## 4. Minimal runtime behavior

Use one small broker-risk monitor beside the current research strategy/execution path. Do not write a second strategy or financial engine. Internal allocation controls requested size; broker admission may reduce that request to the largest whole quantity that satisfies all constraints, or reject it with an explicit reason. Keep the single-position block, per-wave attempt rules and StoneX cap. Open exposure below initial but above its applicable maintenance/liquidation threshold must not be closed solely for being below initial.

Broker-risk equity is cash plus appropriately marked signed open P&L, less actual modeled charges/holds as applicable. It is not the tax-neutralized performance curve, and the legacy half-round-trip-cost reporting mark must not silently become a broker NLV definition. Margin is collateral, not a notional purchase or an expense deducted twice.

Pin one consistent fill/mark convention in BM01. If one-tick slippage is embedded in modeled fills, report it but do not deduct it again as separate expense. Pass the actual modeled entry fill and locked facts into the unchanged protection calculations, with cost-covered floors using their declared price/cost basis. If this differs from the old SeparateCost convention, first produce a matched fill/valuation control with margin enforcement disabled; compare the margin-enabled result against that control so fill-model effects and margin effects are visible separately.

Preserve source order and explicitly define same-observation ordering: observe eligible prices/fills and scheduled requirements, update equity, resolve risk/strategy exit arbitration once, then consider new risk. A broker breach takes priority over a new entry. A pending close keeps ownership and reservations; duplicate or simultaneous strategy/broker close requests share the same remaining position, never sell twice. Confirmed partial outcomes must reduce remaining quantity and requirements truthfully. For the minimum implementation, full fills/full-position closes can be declared assumptions; partial-fill/depth realism remains unqualified rather than hidden.

A forced close fills only at an eligible subsequent observation after the configured response delay, with adverse slippage/charges once. Zero configured delay still cannot use hindsight to fill before detection. Preserve stop gaps, unfavorable prices and possible negative equity; never clamp losses to the trigger or zero. No eligible price before EOF means unresolved exposure and an incomplete case, not a fabricated close. Post-liquidation entry blocking/release follows the selected profile, including any modeled account lock; a zero position alone cannot clear pending orders or costs.

## 5. Replay and focused checks

Reuse immutable market/history/context inputs; no repeated six-month preparation or training. Replay from causal source/candidate inputs, not only the 428 accepted trades. Qualify that the existing 438 pre-capacity opportunities remain complete under changed closure/capacity; if their production depended on old open-position state, replay the existing strategy source path instead. Never import future exit outcomes as runtime decisions or invent a same-wave retry.

Before a new two-year comparison, run only these small focused cases:

1. Entry funding boundary including fees/working holds; internal allocation and actual broker margin differ; StoneX contract16 is refused.
2. Below initial but above maintenance stays open; an actual maintenance/separate liquidation breach triggers the selected response.
3. Margin increase or session cutoff triggers reassessment without a price change; tax/fee changes update next admission and equity correctly.
4. Delayed/gapped liquidation, a rebound after latching, and strategy-close coincidence produce one close and correct costs.
5. Unfilled or missing terminal-price outcomes remain blocked/unresolved; an unexpected partial result records the true remaining exposure and stops/retains if the minimal full-fill profile cannot continue it. No invented flatness, order reversal or lost remainder; full partial-fill/depth simulation is not required for this first scope.
6. Forced closure changes later capacity/quantity without overlap or stale entry replay; a no-breach enabled run matches its exact execution control.

Hand-check opening, marked, closing and post-tax balances, margin/headroom and operation quantities. Reuse existing arithmetic/source proofs. These checks do not authorize production recovery or require a new broad failure-injection framework.

## 6. Results and acceptance

Retain all current columns: tax paid, ending after-tax balance, annual/full-period return, last actual quantity, after-tax capacity, tax-inclusive cash DD/Sharpe, win rate, and trading-only DD dollars/percent/Sharpe. Add rejected-entry count, first breach and cause, breach count, forced-close count/contracts, liquidation charges, minimum maintenance/trigger headroom, unresolved quantity and any zero/negative-equity event.

The event ledger records detection versus request/fill time, source row, account equity, requirement/profile version, original/remaining quantity, fees and final balance. Recalculate all subsequent sizing, tax and performance after any changed execution. Retain the difference between trading risk and tax cash flow.

Acceptance is **a reproducible broker-policy-aware research comparison under named assumptions**, not a guarantee of live survival. Broker margin facts still needing confirmation, trade-print execution proxies, absent depth/partial-fill models and any fixed-current-versus-historical assumptions remain explicit. Full live-equivalence claims require the corresponding account and execution evidence. Source changes and runs begin only under a later implementation instruction; this plan itself changes documentation only.
