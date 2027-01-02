# Morning Bear first-extension exit — retention evidence

**Revision:** 1.0. **Decision:** retain the existing first subsequent native downward-extension profit exit in selected research profile version 9. Do not adopt the post-extension tightening-trail experiment.

This is a documented confirmation of the existing selection. It changes no strategy rule, research pointer, application configuration or code. The original version 9 selection and both comparison studies remain byte-for-byte unchanged.

## Retained behavior

Keep Morning Bear fixed 15-point wave and original DC/entry EMA/ATR/crossing rules. Retain DD1750 per-contract high-water protection, the first subsequent native downward-extension profit exit, the additional current RTH VWAP < frozen entry VWAP − 4 ES points exit, and scheduled flattening. No VWAP entry filter. The earliest qualifying exit governs under the existing research timing conventions. Morning Bull retains its selected 5% locked-threshold seed; both afternoon strategies and all costs, sizing, calibration and session rules are unchanged.

## Alternative evaluated

Instead of closing at the first downward extension, activate a 15-point short-side trail. Seed is 0.75 points (5% of the fixed 15-point Morning Bear threshold), increments double at each further five-point native-extreme decline, and minimum width is 7.50 points. No additional breakeven ceiling was introduced. DD1750, VWAP −4 and session flattening stayed active.

## One contract, no compounding — Morning Bear

Each displayed year/curve uses the same $50,000 starting-capital basis. Full-period Calmar annualizes over two years. Drawdown includes raw-tick unrealized losses and costs. No tax withdrawals, quantity increases or partial reductions; modeled costs are $29.38 per round trip. Global single-position admission was recomputed; both arms admitted the same 86 Morning Bear trades.

| Period | Exit | Trades | Net PnL | Maximum drawdown | Win rate | Calmar |
|---|---|---:|---:|---:|---:|---:|
| 2025 | First extension — retained | 36 | $10,167.32 | $3,034.40 | 83.33% | 4.000 |
| 2025 | Post-extension trail — not adopted | 36 | $9,729.82 | $3,931.30 | 69.44% | 2.983 |
| 2026 | First extension — retained | 50 | $11,818.50 | $2,475.64 | 80.00% | 5.913 |
| 2026 | Post-extension trail — not adopted | 50 | $13,643.50 | $2,596.26 | 64.00% | 5.919 |
| 2025–2026 | First extension — retained | 86 | $21,985.82 | $3,034.40 | 81.40% | 3.932 |
| 2025–2026 | Post-extension trail — not adopted | 86 | $23,373.32 | $3,931.30 | 66.28% | 3.240 |

The trial added $1,387.50 of two-year Morning Bear PnL, but increased its maximum drawdown by $896.90, reduced win rate from 81.40% to 66.28%, and reduced standalone Calmar from 3.932 to 3.240. This is a return-versus-variability trade-off, not evidence that the retained exit wins every metric.

## One-contract portfolio context

| Period | First-extension PnL | Trial PnL | First-extension drawdown | Trial drawdown | First-extension Calmar | Trial Calmar |
|---|---:|---:|---:|---:|---:|---:|
| 2025 | $25,103.92 | $24,666.42 | $4,403.94 | $4,310.68 | 7.421 | 7.347 |
| 2026 | $31,701.26 | $33,526.26 | $3,072.00 | $3,072.00 | 13.747 | 14.634 |
| 2025–2026 | $56,805.18 | $58,192.68 | $4,403.94 | $4,310.68 | 6.821 | 7.015 |

The trial improved the un-compounded portfolio PnL and full-period Calmar slightly. Other three strategies had identical one-contract PnL in both arms; the portfolio PnL difference equals the Morning Bear difference. Do not omit this countervailing evidence when explaining the retention decision.

## Compounded portfolio comparison

Both arms start at $50,000, use selected internal sizing and 10% target / 5% warning buffers, and pay modeled 26.5% tax on positive annual net profit. Tax withdrawals are excluded from trading drawdown/Calmar but affect later contract quantities. Above-15 broker terms remain unqualified.

| Period | Exit | Trading PnL | Maximum drawdown | DD % | Calmar | Ending after tax |
|---|---|---:|---:|---:|---:|---:|
| 2025 | First extension — retained | $129,016.30 | $22,584.39 | 21.59% | 11.951 | $144,826.98 |
| 2025 | Post-extension trail — not adopted | $119,757.10 | $22,217.81 | 22.17% | 10.806 | $138,021.47 |
| 2026 | First extension — retained | $603,391.06 | $96,874.71 | 17.08% | 24.388 | $588,319.41 |
| 2026 | Post-extension trail — not adopted | $608,868.64 | $88,201.26 | 17.17% | 25.695 | $585,539.92 |
| 2025–2026 | First extension — retained | $732,407.36 | $96,874.71 | 21.59% | 15.288 | $588,319.41 |
| 2025–2026 | Post-extension trail — not adopted | $728,625.74 | $88,201.26 | 22.17% | 14.826 | $585,539.92 |

The compounded trial earned $3,781.62 less portfolio trading PnL and ended $2,779.49 lower after tax. Its maximum dollar drawdown was smaller, while its worst percentage drawdown increased and full-period Calmar declined. Morning Bear itself earned $36,367.62 more; the other three strategies collectively earned $40,149.24 less because the changed equity path altered sizing. The accepted identities were unchanged. Do not infer that the Morning Bear rule directly changed other strategies' signal logic.

## Decision and qualification limits

Retain the existing first-extension exit as explicitly requested by the user. Preserve the trial as research evidence rather than deleting or relabeling it. The comparisons are in-sample 2025/2026 sensitivity studies, not independent proof of future performance. Retention recognizes the larger standalone Morning Bear drawdown and lower win rate/Calmar under the trail, along with slightly weaker compounded portfolio performance. It does not establish universal superiority: one-contract portfolio metrics favor the trial modestly. No parameter search, new research run or application deployment is performed by this documentation update.

## Evidence and preservation

- [Selected profile version 9](D:/IFM/Backtesting/Research/selected-research-configuration-v9/profile.json)
- [Selected configuration documentation](C:/repos/ifm-integration-v24/Documents/system/ES-Daily-Selected-Research-Configuration-v1.8.md)
- [One-contract comparison](D:/IFM/Backtesting/Research/morning-bear-extension-exit-vs-trail-single-contract-2025-2026-v1/report.md)
- [Compounded comparison](D:/IFM/Backtesting/Research/morning-bear-post-extension-threshold5pct-trail-compounded-2025-2026-v1/report.md)
- [Machine-readable retention decision](D:/IFM/Backtesting/Research/morning-bear-first-extension-exit-retention-v1/decision.json)

Preserve all previous selections, comparison evidence, research data, the original 259 frozen references and DR1/SB1/V33/V8/R24. Development remains stopped; IN04 deferred. No application code/configuration, financial database, deployment, broker or startup changes.