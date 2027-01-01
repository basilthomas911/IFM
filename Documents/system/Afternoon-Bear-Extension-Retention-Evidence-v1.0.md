# Evidence for retaining Afternoon Bear Extension

**Revision:** 1.0  
**Decision:** User confirmed retaining **all four strategies** in the selected research configuration after the compounded portfolio comparison with Afternoon Bear Extension disabled. This records a research decision; it does not change application code, configuration or live routing.

## Comparison scope

January 2025–December 2026 raw ticks, $50,000 starting shared account and modeled 26.5% annual profit tax. Both arms retain the adopted Morning Bear current-entry EMA check, fixed DD1750 and the selected sizing: $15,000 each for Morning Bear's first 15 contracts, $30,000 per additional Morning Bear contract, and $15,000 per contract for the other three strategies. Target/warning buffers remain 10%/5% on active-strategy allocation.

The experiment removed Afternoon Bear Extension entry candidates before global conflict/single-position admission. It retained all raw observations, indicators, quarterly scales, calibration and H2 history, other strategies' candidate paths, costs, reductions and session flattening rules. Admission, quantities, tax and compounding were rerun from the beginning rather than subtracting a saved strategy subtotal.

## Results supporting retention

| Period | Strategies | Trading net PnL | Maximum trading dollar DD | Calmar | Sharpe |
|---|---|---:|---:|---:|---:|
| 2025 | Selected four | $134,463.84 | $32,855.52 | 10.006 | 3.441 |
| 2025 | ABE disabled | $95,690.24 | $30,123.31 | 7.272 | 2.821 |
| 2026 | Selected four | $315,039.74 | $73,675.50 | 8.358 | 2.625 |
| 2026 | ABE disabled | $263,791.48 | $64,835.23 | 10.385 | 2.746 |
| Full period | Selected four | $449,503.58 | $73,675.50 | 8.896 | 2.992 |
| Full period | ABE disabled | $359,481.72 | $64,835.23 | 7.789 | 2.779 |

Retaining ABE produced **$90,021.86 more trading profit** and **$66,166.06 more ending after-tax capital** ($380,385.13 versus $314,219.07), with **$8,840.27 more maximum dollar drawdown**. Full-period Calmar and Sharpe were higher with all four.

The benefit includes ABE's own **$45,609.64 net trading contribution** and **$44,412.22 additional profit from the other strategies' changed quantities/reductions** under the stronger accumulated capital path. This latter amount is a compounded-account effect, not a separate ABE trade profit.

The selected four-strategy arm executed 452 trades; disabling ABE removed 70 and left 382, with no replacement entries. All retained entry and final exit observations/prices matched. The fresh control reproduced all six selected financial datasets exactly; both arms passed independent raw-mark/fill/fee/tax/reduction/drawdown audits.

## Mixed-year interpretation

Retention is supported by the **full two-year account**, especially the 2025 contribution and capital available for subsequent compounding. It is not a claim that ABE improved every year or every risk measure. Disabling it improved 2026 Calmar and Sharpe and reduced dollar drawdown in both years. Some lower dollar drawdown also reflects smaller accumulated capital and positions: maximum quantity fell from 29 to 24.

Calmar and Sharpe use the same shared-capital daily-return basis, including eligible zero-trade days. Calmar uses annualized linked growth and intratrade percentage drawdown. Sharpe annualizes with 252 periods and assumes zero risk-free return. Tax withdrawals are excluded from trading return/DD but affect later capital and quantities. Strategy contribution ratios are not standalone account results.

This is historical comparison evidence, not independent out-of-sample proof or a broker-execution guarantee. Above-15 broker terms remain unqualified; full fills and fixed modeled slippage are unchanged research assumptions.

## Selected outcome and references

Retain **Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension** as the selected research workload. Do not adopt the disabled-ABE variant. No strategy parameters, entry/exit rules, sizing, calibration or costs change as a result of this decision.

- [Selected research configuration revision 1.3](ES-Daily-Selected-Research-Configuration-v1.3.md)
- [Comparison report](D:/IFM/Backtesting/Research/afternoon-bear-disabled-tiered-jan2025-dec2026-v1/report.md)
- [All-column comparison](D:/IFM/Backtesting/Research/afternoon-bear-disabled-tiered-jan2025-dec2026-v1/comparison.csv)
- [PnL reconciliation](D:/IFM/Backtesting/Research/afternoon-bear-disabled-tiered-jan2025-dec2026-v1/pnl-bridge.json)
- [Verification](D:/IFM/Backtesting/Research/afternoon-bear-disabled-tiered-jan2025-dec2026-v1/verification.json)

Preserve all original study files, profiles, baselines and DR1/SB1/V33/V8/R24. Keep IN04 deferred and Development stopped. This documentation does not authorize application changes, database mutations, deployment, host startup or financial execution.
