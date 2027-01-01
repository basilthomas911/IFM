# ES/Daily selected research configuration

**Revision:** 1.0  
**Selected by user:** 31 December 2026  
**Profile ID:** `ES.Daily.Research.FixedMorningBear.QuarterlyOtherThree.v1`  
**Status:** Selected for subsequent research. This document does not change application code, publications, assignments or Development configuration. IN04 remains paused.

## Selection

Keep **Morning Bear fully fixed, including DD1750**. Apply the frozen quarterly scale to **Morning Bull, Afternoon Bull Fade and Afternoon Bear Extension**. Preserve the original fixed baseline and every completed scaling experiment as historical evidence.

This is a deliberate selection of the configuration qualified in [the fixed-Morning-Bear / quarterly-other-three study](D:/IFM/Backtesting/Research/quarter-three-strategy-fixed-morning-bear-raw-2024-26-v1/comparison.md). It is not a claim that scaling maximizes PnL: the all-fixed comparator earned more over these two years. The selected profile produced more even yearly PnL and a lower full-period portfolio maximum drawdown, while Year 2 drawdown and full-period Sharpe were worse than all-fixed.

## Quarterly scale

For each ET calendar quarter:

1. Compute the pooled arithmetic mean of all observed one-second ES closes in the **previous three completed calendar months**, retaining the qualified research contract-roll convention.
2. Capture the quarter's **first valid observed ES price at or after the actual calendar-quarter boundary**.
3. Set `quarterScale = quarterAnchorPrice / priorQuarterAverage` and keep it fixed for that quarter.

The mean gives each observed second equal weight, is not volume weighted and does not forward fill absent observations. The denominator is not recomputed monthly. Do not multiply the selected quarterly parameters by a new DC price.

Assign the applicable quarterly scale when a wave is created at DC. Existing waves and trades retain their captured parameters. The scale does not move within a wave or trade. A new quarter does not retroactively rewrite existing snapshots.

The actual ES exchange tick remains **0.25 points** and the point value remains **US$50**. Retain intermediate precision and the existing directional executable-price rounding rules. Fractions, indicator periods and currency execution costs do not acquire an extra scaling multiplier.

Historical anchor provenance matters: Q2/Q3/Q4 2024 use the first observed one-second close because earlier raw ticks are unavailable. Such an anchor becomes available only when its bar completes. From January 2025 onward the qualified study uses the first raw trade. The original continuous-contract series is not back-adjusted by this selection. See [quarter factors and source timestamps](D:/IFM/Backtesting/Research/quarter-frozen-price-four-strategy-dc-dd-raw-2024-26-v1/quarter-proof.json).

## Per-strategy contract

| Strategy | Selected point parameters | Preserved behavior |
|---|---|---|
| Morning Bull | Bull floor `10 * quarterScale`; locked threshold `T = max(10 * quarterScale, actual ATR14 at DC)` | Original monthly quantile guard chooses 0.15T / 0.25T entry; retain adopted extension-activated trailing protection |
| Morning Bear | Clock **15 points**; entry **DC minus 7.5 points**; signal-time ATR14 minimum **10 points**; DD allowance **US$1,750 per contract** | Original strong-bear EMA alignment and first subsequent native downward-extension profit exit; no price scaling anywhere in this strategy |
| Afternoon Bull Fade | Uses the quarterly Bull threshold `T`; trailing distance derives from that T | First eligible upward extension; short; target midpoint between DC and extension signal prices; no second scaling of derived values |
| Afternoon Bear Extension | Bear clock and trailing width `15 * quarterScale`; profit distance below actual short fill `7.5 * quarterScale` | First eligible native downward extension; short; existing filters and tick rounding |

**ATR14 values themselves are never price-scaled.** Morning Bull's actual T can still differ between DCs because ATR changes; the quarterly floor and scaling coefficient remain fixed. Once captured, the wave/trade threshold stays locked under the existing rules.

Morning Bull retains the adopted exponential tightening seed: first upward extension activates cost-covered trailing protection; favorable strategy-extreme advance is measured in `5 * quarterScale` point stages; cumulative width reductions follow `0.50 * quarterScale`, `1 * quarterScale`, `2 * quarterScale`, `4 * quarterScale`, etc., with the existing tick-rounded floor of 50% of the locked threshold. Protection never loosens. Threshold-derived entry fractions and exit geometry are not scaled twice.

Morning Bear's DD1750 is the existing **marked trade-PnL high-water drawdown**, approximately a 35-point equivalent for one ES. It is not a fixed US$1,750 loss measured only from entry. Opening/closing costs and tick gaps can affect realized exits. Its DD allowance is not quarterly-scaled and is not multiplied by DC/7,400 or any rolling-price ratio. The DD-only and all-Morning-Bear-quarterly experiments are not selected.

Research needs distinct Bear clock identities: Morning Bear consumes the original fixed-15 clock; Afternoon Bear Extension consumes the quarterly-scaled Bear clock. Do not feed the scaled afternoon clock into Morning Bear. The latter has no Morning Bull calibration guard and no H2 veto. Other strategies retain their qualified H2 contexts from their corresponding quarterly clock histories.

## Unchanged inputs, timing and portfolio rules

- Completed five-minute Wilder ATR14 and EMA20/50/200 retain their existing causal availability and strategy use.
- Morning Bull guard calibration remains monthly, using six preceding complete months and the original five quantiles. Quarterly scaling does not change calibration cadence.
- H2 uses the existing preceding-five-eligible-session rules and qualified price/volume evidence for strategies that use it.
- Morning entries: **09:30–11:00 ET**; Bull Fade: **13:30–15:00 ET**; Bear Extension: **13:30–15:45 ET**. Windows are start-inclusive/end-exclusive.
- Regular flatten: first actual observation at/after **15:45 ET**, retaining the qualified shortened-session 12:45 safety cutoff and calendar clipping.
- One open ES position globally in this research. Recompute chronological capacity from all independent candidates; preserve overlap blocking and the archived same-observation conflict policy. Runtime router ambiguity behavior remains separately governed by its existing design.
- Qualification is one-contract research, not compounded sizing, tax or broker-margin simulation. Preserve the study's modeled US$29.50 round-trip costs, US$29.48 from July 2026, and existing fill/slippage treatment. This does not amend application broker cost policies.

## Selected evidence and comparison

Two raw-tick years: **December 2024–November 2025** and **December 2025–November 2026**. All 499 raw sessions were processed by the qualified source generation; the comparison scores the same **482 eligible sessions** and preserves the original **17 exclusions**. Initial June–November 2024 calibration retains the original bar-based seed history, recalculated under the selected quarterly branches.

| Period | Selected trades | Selected net PnL | Selected max drawdown | Selected Sharpe proxy | Selected win rate |
|---|---:|---:|---:|---:|---:|
| Dec 2024–Nov 2025 | 196 | US$24,180.50 | US$5,493.50 | 3.344 | 64.29% |
| Dec 2025–Nov 2026 | 238 | US$24,068.50 | US$4,913.00 | 2.822 | 63.45% |
| Full two years | 434 | US$48,249.00 | US$5,493.50 | 3.055 | 63.82% |

Drawdown includes intratrade marked PnL. Sharpe is the annualized realized daily dollar-PnL proxy including eligible no-trade days, not compounded account-return Sharpe.

The all-fixed baseline remains **428 trades / US$51,438.56**, maximum drawdown US$6,380.50, Sharpe proxy 3.241 and win rate 64.95%. It remains immutable and available as the comparator. Morning Bear's **73 trades / US$18,359.38** match exactly between the selected profile and the all-fixed baseline.

Qualification recomputed all **444 independent candidate paths from raw ticks** and then reran global single-position capacity, yielding 434 accepted trades. It did not splice together previously accepted portfolios. All Morning Bear signal/entry/protection values remained fixed, and all accepted Morning Bear entry/exit records and marked financial paths matched the comparator.

Evidence:

- [Selected results and full yearly strategy breakdown](D:/IFM/Backtesting/Research/quarter-three-strategy-fixed-morning-bear-raw-2024-26-v1/comparison.md)
- [Selected metrics CSV](D:/IFM/Backtesting/Research/quarter-three-strategy-fixed-morning-bear-raw-2024-26-v1/comparison.csv)
- [Qualification verification](D:/IFM/Backtesting/Research/quarter-three-strategy-fixed-morning-bear-raw-2024-26-v1/verification.json)
- [Immutable study completion receipt](D:/IFM/Backtesting/Research/quarter-three-strategy-fixed-morning-bear-raw-2024-26-v1/completion-receipt.json)
- [DD-only quarterly comparison — not selected](D:/IFM/Backtesting/Research/morning-bear-quarterly-dd-only-hybrid-raw-2024-26-v1/comparison.md)
- [All Morning Bear points quarterly comparison — not selected](D:/IFM/Backtesting/Research/all-four-quarter-frozen-points-raw-2024-26-v1/comparison.md)

## Selection boundary and preservation

This record selects a **research profile only**. It does not edit application code, mutate saved application/backtesting configurations, issue a new publication, grant financial admission or authorize a Development restart. Reusing this selection in an application would be separate implementation and qualification work.

Preserve DR1/SB1/V33/V8/R24, the all-fixed research baseline, all completed experiments, original receipts and prepared inputs. Keep IN04 paused and Development stopped. Do not relabel past evidence as application qualification or rewrite historical study manifests to mark them selected; the separate selection record points to their immutable evidence.
