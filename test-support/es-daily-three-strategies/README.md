# Daily ES independent numerical reference

`core-golden.json` contains independently exported Python research expectations for the Original threshold configuration tested on 2026-12-05:

- 934 H2 pressure-filter inputs and exact acceptance/reason outputs.
- 925 morning guard inputs and expected 15%/25%/skip choices.
- 360 six-month fold quantile inputs and NumPy expectations.

The fixture is portable; unit tests consume its copied output and do not read development databases, request provider data or trade. It is calculation coverage, not full actor/emulator lifecycle proof.

Regenerate only from the saved local research inputs with:

```powershell
.artifacts/es-backtest-venv/Scripts/python.exe -B scripts/Research/Export-EsDailyThreeStrategyReference.py
```

The exporter separately verifies the archived full-portfolio reference, removes legacy rebound candidates before arbitration, and writes the three-family reference and source hashes under `.test-results/es-daily-three-strategy-implementation/reference/`. Do not substitute ATR-only configurations, the older logistic morning policy, bar H2 history for raw-native H2 history or future-month calibration data. No downloads or orders are performed.

The versioned original-asymmetric C# calculation is also checked against 154,319 saved native DC/extension events across 756 local source inputs; the run evidence is `detector-parity-verification.json` in the implementation result directory. That comparison and the unit tests leave the existing symmetric calculation unchanged.
