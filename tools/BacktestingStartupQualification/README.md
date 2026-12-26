# Daily futures startup qualification

This backend-only component driver runs the ordinary Backtesting application startup against fresh, genuinely provisioned private resources. It does not publish a replay command or start the market-event replay. The normal public launcher and HTTP contracts cannot select this diagnostic mode.

```powershell
dotnet build tools/BacktestingStartupQualification
dotnet run --no-build --project tools/BacktestingStartupQualification -- run <frozen-source.json> <frozen-preset.json>
```

The private resource owner must first produce `.artifacts/blocker-resolution/evidence/daily-startup-resource-receipt.json`. This is evidence of **actual** PostgreSQL database/role/comment, authenticated private named NATS account/server, and the matching mutable-directory owner marker. The driver verifies the closed `BacktestingRunTargets` catalog and preserves the protected generation metadata directory. It does not manufacture resource existence, credentials or Docker container identities.

The driver holds a real `StackSessionLease`, owns the child through a Windows process job, and writes the normal child/process ownership receipt. The child must pass the ordinary `ReplayWorkerInvocationGuard`: exact frozen input, source/preset hashes, target manifest, protected generation metadata, live controller identity, stack token, tracked child identity and mutable owner marker. Failed owned children cannot be resumed or have ownership receipts overwritten. Provision a fresh namespace for another process attempt; prior artifacts remain evidence.

For a stalled diagnostic, the resource owner can create `startup-stop.request` in the protected generation-metadata directory. The controller then sends the ordinary owned `Stop` pipe command and allows 45 seconds for joined cleanup before terminating its dedicated child job. A five-minute physical diagnostic deadline follows this same path. Neither a stopped attempt nor a forced termination qualifies as success.

The `--qualify-startup-only` child switch is backend launch configuration, never case data. The worker runs ordinary bootstrap, published-parameter import/application, reference/history preparation, readiness, capital/authority preparation, actual logical timer registration, and independent host-pinned capability admission. Admission verifies the real PostgreSQL settings and login/database owner marker, authenticated NATS endpoint/principal, owned ledger destination/account, and normal Bollinger history query. It records actual adapters, actor factories and activation states; method counts alone cannot establish this proof.

Only after positive readiness does the worker write `startup-only-qualification.json`. It requires zero durable orders, positions and broker order observations, returns **before** `Market.RunAsync`, and follows normal joined host/actor/native-child shutdown. It does not write a normal full-lifecycle completion receipt. A startup-only receipt is not evidence of profitable/loss trading or financial lifecycle durability.

Daily futures selection is explicit: `TradingWorkload:Profile = DailyFutures.v1`. The Full trading default is unchanged. Normal ES/VX analytics, workflow preparation, Market Outlook and financial recovery remain selected. Options workers/products/parameter defaults are excluded through the explicit workload, not an options-healthy placeholder.

For the authenticated file source, raw storage remains enabled. Its source-health provider authenticates the original archive bytes and verifies the actual native children; queue health still comes from the real private broker consumer. Metadata may explicitly declare `Scylla = NotSelected.FileReplay` only for this workload and file source. No CQL resource or credential is claimed prepared. Its schema is not created, and unexpected CQL access fails credential resolution. Normal live/raw-publisher source health and normal schema selection remain the defaults outside this explicit source ownership.

The 133-session prepared feature cache has strict implementation/runtime fingerprints, including the Core assembly. Freeze participating feature binaries before preparing it, then reuse it across fresh resource namespaces. Changing a participating binary requires an intentional new preparation. Never rewrite its header to conceal a changed implementation.
