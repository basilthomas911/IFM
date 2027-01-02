# Selected StoneX research IOC execution policy

Revision: 1.0. Status: user-selected research execution policy. This is a companion to the unchanged [selected strategy configuration revision 1.8](ES-Daily-Selected-Research-Configuration-v1.8.md), not a Development or live-broker rollout.

## Selected rules

| Item | Research policy |
|---|---|
| Entry window | One 30-second overall parent-entry deadline, starting before the first child. Never reset it per clip or quote. |
| Entry clip | At most 20 contracts, also bounded by remaining approved quantity, remaining reserved capital and usable displayed best-price quantity. |
| Participation | Up to 100% of usable displayed best size. Remove the former arbitrary 25% restriction. Displayed quantity is not a fill guarantee. |
| Order price | Capture the fresh ask for a buy or bid for a sell when sending each marketable IOC. An individual clip may cancel if price moves before arrival. Do not automatically sweep unseen depth or place every clip at the outer price bound. |
| Sequencing | One unresolved child at a time. Reconcile its final fill/cancel result before another child; track total filled and remaining quantities without overfilling. |
| Initial child | Send immediately when its usable quote and admission are available. |
| Subsequent children | After a qualifying fresh replenishment observation, delay 150–750 ms before the next entry IOC, with the distribution centered at approximately 300 ms. Recheck current book, remaining quantity, deadline and exits before sending. |
| Adverse bound | Freeze the initial ask/bid. Buy: stop if ask is strictly above initial ask + 1.00 ES point. Sell: stop if bid is strictly below initial bid - 1.00. Equality remains eligible. Never re-anchor on a retry. |
| Breach action | Latch the breach, stop new entry clips and urgently close all partial exposure. A later favorable quote cannot restart that parent. A favorable move alone does not trigger this guard. |
| Deadline action | Stop further entry attempts at 30 seconds. Retain protection of any partial position; deadline alone does not force it flat. This is an entry retry limit, not the position holding period. |
| Other interruptions | Full fill completes entry. An earlier strategy exit, risk reduction or scheduled flatten interrupts further entry attempts. Reconcile actual inventory before closing. |
| Independent exits | Urgent closes, reductions and scheduled flattening bypass entry jitter and the entry price bound/deadline. The qualified research model uses up to 20 contracts per close clip at usable best size. Closing must not reverse the position. |

An IOC child cancels its unfilled remainder immediately; 30 seconds is the overall retry window, not a resting limit-order expiry. Normal session flattening remains 15:45 ET with the existing qualified early-session calendar. There is no new loss-triggered day lock.

After successful entry completion, normal strategy/risk protection governs the position. The one-point entry bound is not a new lifetime stop.

## Replenishment and jitter in the qualified model

The jitter distribution is `150 + 600 × Beta(2, 6)` milliseconds: bounded by 150 and 750 ms, with a theoretical mean of 300 ms. The qualified runs use seed `20270102` and a reproducible per-parent stream common to the 30- and 60-second comparisons. Their observed planned-delay means were 296.79 and 297.04 ms. A single seed is not a statistical confidence interval.

The saved genuine BBO caches contain snapshots at trade messages, not every intervening MBP-1 quote event. Consequently the study **does not prove actual queue replenishment**. Its explicit proxy resets a price's consumed allowance only on a fresh source observation at least 100 ms after that price's prior liquidity epoch. An unchanged or stale observation does not create liquidity. The same proxy applies to independent research exits. Uncovered periods use labeled synthetic one-tick BBO and modeled displayed size 14.

After the first child, the model schedules jitter from the first fresh qualifying observation after the prior child's arrival observation. Later updates during the wait do not restart the timer. Breach monitoring remains active during the wait; execution uses the current quote at send/arrival, not the quote that started the delay. Independent exits do not wait for entry jitter. These are model mechanics, not a claim that genuine order queues refresh every 100 ms.

The central scenario also retains 25 ms simulated latency each direction and a nonbinding safety ceiling of 600 entry attempts. These are recorded scenario assumptions; they are not confirmed StoneX service limits. Unresolved research closes stop the scenario after its separate 120-second safety limit rather than fabricating fills; that limit is not permission to abandon a real open position.

## Costs, strategy and sizing scope

Retain provisional StoneX fees of $2.19 per contract per executed side. IOC fill prices already model BBO/latency execution, so do not additionally charge the historical fixed one-tick-per-side slippage. Partial reductions pay their actual modeled fill costs. No new account-specific broker fee quote is established here.

The four strategy rules, signal/calibration inputs and selected internal sizing policy are unchanged: Morning Bear reserves $15,000 per contract for the first 15 and $30,000 per additional contract; the other three reserve $15,000 each throughout. Keep the 10% target/5% warning buffers, global single-position ownership and no additions after the initial entry parent. The entry clips complete one approved parent intent; they are not separate strategy admissions.

Starting capital, taxation and withdrawals remain explicit study parameters. The qualified execution comparison starts at $250,000, assumes zero tax and has no withdrawals. Adopting this execution policy does not replace the unchanged $50,000/26.5%-annual-tax historical strategy reference or establish Bermuda tax treatment.

## Qualification evidence and selection

| 2025–2026 comparison | Filled / requested contracts | Fill rate | Trading PnL | Ending equity | Maximum drawdown | Maximum DD % |
|---|---:|---:|---:|---:|---:|---:|
| Original central: 5-contract clips, 25%, 2 seconds, no replenishment | 5,372 / 13,067 | 41.11% | $537,870.64 | $787,870.64 | $60,417.18 | 15.88% |
| **Selected: 20-contract clips, full best size, jitter, 30 seconds** | **21,528 / 26,890** | **80.06%** | **$2,207,557.36** | **$2,457,557.36** | **$266,444.47** | **25.35%** |
| Unselected: same settings, 60 seconds | 21,551 / 26,840 | 80.29% | $2,173,931.62 | $2,423,931.62 | $302,042.01 | 25.35% |

Only one 30-second parent reached its deadline: November 23, 2026 Morning Bull filled 116 of 163 contracts. The 60-second case completed all 163 in 42.136 seconds, increasing that trade's loss from $104,508.08 to $140,263.94. Subsequent sizing changes left the 60-second portfolio $33,625.74 behind. Both cases had 94 adverse-bound stops; almost all remaining unfilled quantity came from the one-point guard. This sample does not establish a universally optimal deadline.

Requested quantities differ through compounding. Dollar and percentage drawdown maxima can occur in different episodes. More fills increase both profit opportunity and exposure; this selection is not an exposure-neutral safety improvement.

- [Frozen comparison, yearly results and limitations](D:/IFM/Backtesting/Research/bermuda250k-central-ioc-20clip-jitter-30s-60s-v1/report.md)
- [Independent accounting and execution verification](D:/IFM/Backtesting/Research/bermuda250k-central-ioc-20clip-jitter-30s-60s-v1/verification.json)
- [Window-sensitive trade](D:/IFM/Backtesting/Research/bermuda250k-central-ioc-20clip-jitter-30s-60s-v1/window-difference.json)
- [Selected execution policy pointer](D:/IFM/Backtesting/Research/selected-research-execution-policy.json)
- [Immutable execution selection record](D:/IFM/Backtesting/Research/selected-research-ioc-execution-policy-v1/policy.json)

The comparison is an execution overlay on frozen selected strategy entry/exit decision paths. It does not recompute fill-sensitive strategy anchors/stops from IOC average fills. Historical display may not be accessible in full; endogenous market impact, full quote-event replenishment, real-broker failures and above-15-contract StoneX margin/execution terms remain unqualified. It is approximate research evidence, not an executable fund-return forecast.

## Binding and preservation

New research using this selection must explicitly identify this execution policy and record its parameters and quote coverage. Existing drivers do not become policy-aware merely because this document exists. Keep historical next-trade/fixed-slippage and earlier IOC comparisons unchanged and labeled with their original execution models; do not relabel their results as outcomes of this policy.

The version-9 strategy selection, all existing evidence and DR1/SB1/V33/V8/R24 remain preserved. This selection changes research documentation and its selection record only. No application code/configuration, Development startup, broker execution, paid download or database change is authorized. Development stays stopped and IN04 remains deferred. The future live executor requires its own design and qualification; this selection does not deploy it.
