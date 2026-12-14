# Controlled automatic exit evidence

`Verify-BacktestingControlledExit.py` reads a completed
`Verify-IFMBacktestingRun.ps1` report and its original immutable Results artifact.
It performs no API, database or process operations. Run it before retiring the
mutable run, or pass a byte-identical retained Results copy.

Supply `--matrix`, its predeclared `--matrix-sha256`, `--scenario`, `--execution`,
`--results`, and a new `--report` path. The matrix's `ExitCases` entry pins the
source, preset, strategy, stop/flatten reason and exact monitor-trigger instant.

The existing accepted-results validator verifies joined completion, all owning
reconciliations, financial journals, accepted opening/closing fills, source and
run identity, and artifact hashes. Additional controlled checks require exactly
one ES contract and the declared policy, committed monitor reason and exact
monitor-trigger instant. Accepted closing fills must follow that intent within
the original source interval; strategy intent and broker execution are separate
causal steps. A target exit, manual stop, EOF,
unjoined worker or stale monitor cannot substitute for the declared exit.

This qualifies controlled execution mechanics only. Historical returns, genuine
full-day comparison and same-package repeatability remain separate gates.

Regression checks:

```powershell
python -m unittest discover -s scripts/Backtesting/tests -p test_controlled_exit_qualification.py -v
```
