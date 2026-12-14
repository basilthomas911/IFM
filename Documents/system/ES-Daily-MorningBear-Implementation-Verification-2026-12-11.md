# ES/Daily morning bearish implementation and verification

2026-12-11. Adds the explicitly requested fourth candidate to the existing actor-based three-strategy implementation. This document supplements the [original implementation plan](ES-Daily-Three-Strategy-Actor-Implementation-Plan-v0.1.md); its historical three-policy qualification is preserved.

## Frozen strategy

- ES outright futures, Daily horizon, USD, multiplier $50/point, quarter-point ticks. Emulator only; shared capacity stays one ES contract across all four strategies.
- Original asymmetric ITI detector. Bearish clock threshold is fixed at 15 points.
- Completed five-minute EMA20 < EMA50 < EMA200 at the downward DC. Membership stays frozen for that wave.
- First crossing of DC minus 50% of threshold (7.5 points), 09:30–11:00 Eastern, on a wave whose DC occurred in the regular session.
- Latest completed, causally available five-minute ATR14 at the entry signal must be at least 10. A rejected original crossing is consumed; a later ATR improvement cannot create a late retry.
- No HMM, logistic, path/VWAP or H2 filter is added to this simple morning-bearish candidate. Existing three policies retain their existing guard/filter behavior.
- Exit on the first downward native extension after entry, $2,000 trailing marked-P&L drawdown, or 15:55 Eastern (12:45 shortened-session cutoff). A new DC or EMA change alone is not an exit. Drawdown has priority over extension on the same source frame.

## Cash drawdown and costs

For one filled ES short, mark = (actual entry fill − current trade price) × 50 − actual opening commission. Peak = max(0, every prior mark). Exit when peak − mark ≥ 2,000. Both commission and the high-water mark are persisted in the position-monitor actor checkpoint.

After positive marked profit, the stop is 40 points above the best subsequent low. Starting from peak zero, the exact initial price boundary is entry + (2,000 − opening commission)/50; the actual quarter-point market observation determines when it crosses. Execution slippage is already present in actual fill prices and is not charged a second time. Closing fees and execution gaps still affect realized results.

Research independently subtracts half its modeled round-trip costs from marked P&L. Twelve saved raw-tick research drawdown exits are checked against their recorded entry, favorable-low and exit prices; each positive-peak exit is a 40-point rebound. This does not replace genuine emulator lifecycle tests or claim historical P&L equivalence.

## Actor, publication and recovery ownership

The session actor emits a committed versioned opportunity. The existing workflow independently verifies that source, freezes selection/market evidence, composes a short, and requests normal portfolio/fund risk authorization. The order actor and emulator produce actual fills. Position/exit actors persist monitoring, high-water P&L and closing intent, close the filled contract and release capacity. No strategy database writes or orders occur inside the pure calculation.

New policy: `ES.Daily.MorningBear.ATR10.Drawdown2000.v1`; enum value 3 is appended, preserving original values 0–2. `EsDailyStrategyParameterSet.Create(MorningBear)` supplies the researched typed parameters. Published bundles accept exactly the legacy three kinds or all four distinct kinds. Resume, permission preparation and monthly renewal use the selected dependency count. Changing ATR10 or drawdown2000 fails publication validation. Portfolio/fund budgets are never bypassed; a $1,000 loss budget rejects the $2,000-plus-cost candidate.

Nullable contract tails preserve old MessagePack array shapes and parameter hashes. Historical three-policy activations omit the new policy and cannot begin fourth-policy trading. The new fields in Rust are generated display contracts, not Rust strategy decisions. The complete committed entry remains available; the new selector explanation row includes its hash and essential inputs within the unchanged 4 KB limit.

## Qualification scope

Evidence directory: `.test-results/es-daily-four-strategy-verification-2026-12-11`.

The expanded automatic matrix contains 41 cases: 33 normal/fault/filter/window cases and eight input-recovery/position-protection cases. Three H2 rejection cases intentionally create no order; the other 38 must genuinely open and completely close through the emulator. Assertions include opposite closing quantity, two filled orders, flat broker position, matching cash/P&L, no held/working/position reserves, no duplicate settlement after replay, restart recovery and durable subscription handoff.

These isolated fixtures use the existing synthetic execution funding profile. They qualify application behavior, not historical strategy profitability or a $50,000 production allocation. Existing opt-in tests remain explicitly reported as skips; three indicator-projection tests requiring a configured running Backtesting database are outside this qualification while Backtesting remains on hold.

On-demand runner: `scripts/Verification/Verify-EsDailyFourStrategies.ps1`. It builds Release artifacts, runs relevant units and all 41 automatic cases, and writes explicit TRX and qualification evidence.

No paid data, live orders, Development publication changes or Backtesting controller/replay startup are performed by this implementation qualification.

## Results

Completed successfully on 2026-12-11 using .NET 11 Release artifacts.

| Check | Passed | Existing skipped |
| --- | ---: | ---: |
| trade-unit-complete.trx | 2751 | 2 |
| reference-unit-complete.trx | 351 | 0 |
| four-strategy-application-unit.trx | 203 | 15 |
| serialization-unit.trx | 17 | 0 |
| morning-bear-emulator.trx | 9 | 0 |
| four-strategy-existing-emulator.trx | 32 | 0 |
| Rust typed/display contracts | 11 | 0 |

**3,374 passed; 17 existing opt-in skips.** The 41 automatic cases are the disjoint union of the nine morning-bearish cases and 32 existing-strategy cases, all using the new four-policy publication. They prove 38 complete round trips and three intentional H2 no-order rejections. Canonical loaded-assembly hashes agree across both runs.

Generated Rust contracts reproduce exactly. Runner syntax and coverage partition checks pass. Full Trade and Reference unit assemblies passed; Application units are restricted to relevant ES/Daily checks with Backtesting-only persistence tests excluded as described above. No source check was relaxed to claim success.

The initial expanded run exposed a real selector explanation-row overflow. The bounded new-policy G23 evidence now retains the original decision hash and essential inputs, while the full entry remains in committed source/request history. The nine new emulator cases were rerun after that correction. Superseded attempts and the pre-change baseline are not included in final passing totals.

Machine-readable counters, case names and loaded-assembly hashes: `.test-results/es-daily-four-strategy-verification-2026-12-11/final-qualification.json`.

Implementation qualification is complete. Running Development binaries and its existing three-policy assignment have not been replaced or activated by these tests. Enabling the fourth policy in that stack requires publishing/assigning a new four-policy bundle under sufficient existing portfolio/fund risk authority; this qualification does not silently modify that authority.

