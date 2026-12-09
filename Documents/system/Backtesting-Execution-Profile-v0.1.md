# Backtesting execution costs and broker response latency

The isolated ES/Daily worker accepts explicit `SlippageTicks` and `BrokerResponseLatency` in its frozen application preset. The original technical qualification preset remains zero/zero. No new costs, latency or capital are approved as product defaults.

## Execution model

For one ES outright contract (USD, multiplier 50, tick 0.25), buys execute at the current qualified ask plus the configured number of ticks; sells execute at the qualified bid minus that number of ticks. A limit order fills only when this adverse execution price still satisfies its approved limit. Slippage never changes the source quote, its timestamp, depth, generation or provenance. Withdrawn, unavailable, future or stale books cannot execute. Nonpositive prices and quotes outside the actual ES tick grid cannot execute.

The broker emits the adjusted execution price as the actual fill. Positions, actual-fill cost basis, realized P&L, commissions and normal financial ledger posting all consume that same price. Costs are not deducted a second time as a reporting adjustment. Margin and risk/capacity checks remain independent. The risk policy must explicitly allow at least twice the configured per-side slippage in its total risk allowance; an allowance is a risk reserve, not a fabricated fill-price adjustment.

Nonzero broker response latency delays Place, price-only Modify and Cancel effects. Dispatch returns an accepted-for-dispatch receipt immediately, retaining an immutable, idempotent pending operation in the run-owned emulator checkpoint. It does not imply an acknowledgement, cancellation or fill. At the due logical instant the operation is revalidated and its broker facts are committed through the normal observation/financial path. Place and Modify may then match the current genuinely published book, subject to freshness, liquidity, expiry and limit checks. Cancel takes effect only when due; fills before that instant remain real fills. Expiry before delayed acceptance produces an explicit broker rejection.

The response schedule uses the run's `ReplayTimeProvider`. It does not sleep in physical time or await a future timestamp while holding the current causal frame. The coordinator can drain the dispatch frame, then open a new timer frame. Due broker facts register their ordinary order/account causal work in that new frame; progression waits for that actual work. Existing same-instant ordering remains: source inputs precede logical timers, with timer registration order breaking equal timer deadlines.

The original bid/ask price and decimal representation are returned directly when slippage is zero. Old zero-profile checkpoint fields remain absent, and profile changes cannot reinterpret a previously committed ledger. These bindings require the owned historical clock; ordinary Development/live/default execution retains its existing behavior.

## Boundaries and recovery

Version-one nonzero costs/latency support one ES outright only. They do not qualify option combos, additional instruments, market depth/queue modeling or multi-contract partial execution. Existing zero-profile broker and combo mechanics remain available under their existing contracts. Input limits of 0–1,000 ticks and 0–one minute are validation bounds, not recommended values.

Queued operations are bounded and durable. Repeated dispatch preserves its original receipt and does not add another timer or order. Failed commits retain the existing emulator uncertainty/recovery semantics. A retained pending-operation ledger does not automatically resume a failed historical run: it is preserved for explicit reconciliation, and a subsequent Start uses fresh isolated storage. At EOF or Stop, pending future broker responses remain visible and prevent a false reconciled/completed claim; replay does not advance beyond the accepted range to force them through.

## Evidence

Controlled tests cover adverse long/short prices and limits, actual cash/P&L, default decimal-byte compatibility, fresh/stale/withdrawn/expired quotes, future timer-frame order/account draining, delayed Modify/Cancel, operation idempotency, profile fences and pending-run refusal. PostgreSQL integration covers actual slippage-adjusted engine fills through the owning accounting model and `GeneralLedgerStore`, once-only commissions, gain/loss cash, released margin and replay idempotency. These are execution-mechanics and store tests. A genuine historical **full application** round trip with nonzero latency remains a separate acceptance requirement; these tests do not substitute for it.
