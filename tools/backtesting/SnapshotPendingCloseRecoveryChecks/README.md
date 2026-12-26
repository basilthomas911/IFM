# Focused retained pending-close checks

These executable checks use the immutable exported original records for the isolated 9825 Morning Bull attempt and the normal emulator-to-application mapper in memory. They start no actors, broker owner, database or market replay. They test the harness recovery adapter only: exact existing pending close, changed/duplicate/foreign/stale rejection, already-filled flat coverage, explicit original ACK10/causal frame20 and genuine quote11 source evidence. They never publish that quote or submit/cancel an order.

The qualification run and 26 results are retained under `D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/minimal-pending-recovery-v1/checks-result-v2.json`. Output creation is exclusive; keep prior evidence and select a new output path before deliberately repeating this case. The same-packet guard rejects ownership changes; generic interrupted recovery is outside this minimum contract.

The recovery runner requires a separately authenticated physical-exclusion proof before any financial execution. `--validate-before-exclusion` performs metadata validation only and cannot start a session.
