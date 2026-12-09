# Backtesting chart impact qualification

This offline component harness replays an unchanged prefix of an already verified local ES MBP-10 archive through the actual native replay book. It compares the actual backend chart publisher/cache and one physical-second cache query/JSON-serialization load with that observer absent. It never starts actors, writes trading databases, creates orders, acquires provider data or submits live orders.

The first untimed native pass warms managed/native call sites. Three or more paired measurements alternate off/on and on/off. Every measured trial must produce the same native execution-volume, price-volume, final-price and end-clock checksum. Process wall time, CPU, allocations, native-call sampled latency and cache-query latency/response bytes are reported. A standalone-prefix result does not qualify full API/strategy/financial execution or HTTP/GPU/rendering overhead. Original source values/timestamps remain unchanged.

Build only in an isolated output directory:

```powershell
dotnet build tools/BacktestingChartImpact/BacktestingChartImpact.csproj --artifacts-path E:/IFM/Backtesting/finance-build -p:UseArtifactsOutput=true

dotnet E:/IFM/Backtesting/finance-build/bin/BacktestingChartImpact/debug/BacktestingChartImpact.dll <absolute-frozen-single-session-source-manifest.json> <new-absolute-evidence-directory> 1000000 3
```

A full-product comparison must additionally match actual strategy/fill/financial results under the identical frozen input and capital. Run that only through the authorized isolated controller when it is ready, using the explicit qualification observer toggle. Do not stop another active run to obtain a measurement. Repeated paired overhead is workload- and contention-dependent; report its spread, not only its median.

For a contained managed transport change, freeze both harness dependency directories before timing. Append `process off-only` and use `50000 1` to run one charts-off trial per invocation (plus discarded warmup), then alternate the frozen before/after harnesses for at least three pairs. This mode reports no chart-overhead percentage. Verify identical input/native semantic hashes and retain the timing spread; allocation reduction alone does not prove a throughput gain. Source verification/decode remains outside the measured prefix replay.
