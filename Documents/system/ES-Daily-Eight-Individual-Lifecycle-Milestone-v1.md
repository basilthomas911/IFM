# Eight individual ES Daily financial lifecycles — basic milestone

**Status: 8/8 individual controlled cases passed.** Each strategy has one profitable and one losing complete lifecycle through the shared C# workflow, normal risk, single actor and emulator, with financial recording, flat reconciliation and shutdown evidence. Development remains stopped and DR1/SB1 are preserved.

These results are from **different sealed candidate versions**, not one same-build batch. The final case was executed in this task; the other seven pass receipts were independently reread without starting additional financial runs. This milestone does not accept whole SP13, broader repeat/recovery/UI/performance qualification, development deployment or production readiness. Overall accepted implementation work packages remain **13/20 (65%)**.

| Strategy | Case | Runtime package | Actual fixture net PnL | Result receipt |
|---|---|---|---:|---|
| Morning Bull | Profit | V29 | $1,248 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-04da4909553d43d2ae043bc392074a48/independent-lifecycle-assertions.json) |
| Morning Bull | Loss | V29 | −$502 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f69a8369a2854a2c8587364018c7c57c/independent-lifecycle-assertions.json) |
| Morning Bear DD1750 | Profit | V30 | $398 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-0dfc6a059b6a48ab8c08dc273c44fdc7/independent-lifecycle-assertions.json) |
| Morning Bear DD1750 | Loss | V33 | −$1,752 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-b23f2b11d22d45399a6d284959997206/independent-lifecycle-assertions.json) |
| Afternoon Bull Fade | Profit | V32 | $260.50 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-f9b672724702455cb33dc492928926c8/independent-lifecycle-assertions.json) |
| Afternoon Bull Fade | Loss | V33 | −$502 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-d120dadaa5a54d2bb1f6e0a94bedee0b/independent-lifecycle-assertions.json) |
| Afternoon Bear Extension | Profit | V32 | $373 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-23882a050f2f4bf8a63be8b881c3bdc3/independent-lifecycle-assertions.json) |
| Afternoon Bear Extension | Loss | V33 | −$752 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-701bc2bba8344cdf8c8585bfafcd4218/independent-lifecycle-assertions.json) |

Every row's root invocation reports lifecycle qualification, owner join and safe infrastructure stop; independent economic assertions report passed and flat. [The pinned eight-case readback](D:/IFM/Backtesting/B3-Control/b5-afternoon-bear-extension-loss-control-v1/eight-individual-lifecycle-readback-v1.json) records the exact root and assertion hashes and actual amounts.

These are **SyntheticControlled application fixtures**, deliberately exercising valid profitable and losing paths. The figures are not research backtest returns, portfolio performance or estimates of expected trading profitability; do not aggregate them into portfolio statistics. Expected economics were external to each trading runtime. Actual fills, fees, cash and durable postings determine each result. Known pre-admission startup diagnostics and earlier failed technical attempts remain documented in their case reports rather than hidden or counted as passes.

The [implementation plan](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md) retains the remaining qualification gates. A same-build suite would require its own explicit execution evidence; this document makes no such claim.
