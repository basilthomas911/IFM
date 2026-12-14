# ES/Daily raw-tick burst measurements

Offline research and isolated emulator infrastructure only. No Development restart, backtesting controller, paid data, live orders, source coalescing, or production strategy changes.

`prepare.py` scans all 499 daily raw plans across December 2024–November 2026. It selects the highest-count second in each year's morning, early-afternoon and late-afternoon entry window, plus the busiest five-second genuine accepted-signal window for each of the four policy branches. Each peak-second sample includes two seconds before and two seconds after it. Selection is a throughput stress test, not a trading model or performance selection exercise.

The generated Release/.NET 11 C# runner calls the compiled production `EsDailySessionCalculation.Observe` and `EsDailyMonitoring` code. It enables morning bearish with its ATR ≥10/$2,000 policy. Original prices, sizes, repeated timestamps and row order are retained. Both native clocks advance. Every earlier source record and the completed-bar warmup are replayed before capturing the checkpoint. Prior eligible history and monthly guards are loaded from the frozen research archive; their receipt identities are offline compatibility identities, not asserted to be production actor authorities. No empty detector is substituted at the burst boundary. Indicators are prepared before the timed stage, as they would be read from a completed indicator cache.

Four modes are measured: calculation with recorded pacing; calculation unpaced; unmodified production input WAL plus calculation with recorded pacing; WAL plus calculation unpaced. Three complete JIT warmup iterations precede measurement. Recorded pacing uses a dedicated busy-pacing producer, so Windows async timer granularity does not deliberately batch arrivals. OS scheduling lag remains measured separately. Unpaced mode is an overload/drain test, not realistic arrival latency.

## Timing boundaries

- `ServiceUs`: the production session/position calculation and offline capacity/fill bookkeeping. No SQL, NATS, risk authorization, order submission or external fills.
- `AdmissionUs`: intended recording-relative arrival to producer capture, including OS scheduling delay. Producer bookkeeping/JSON serialization follows capture and is visible in capture-to-completion latency.
- `DurableWaitUs`: capture to observable completion of the unmodified WAL append/fsync; includes serialization, journal batching and continuation scheduling.
- `QueueUs`: durable completion (capture for calculation-only mode) to calculation start. Report separately from service time.
- `CaptureToDoneUs`: producer capture through calculation completion.
- `DueToDoneUs`: intended recording-relative arrival through completion, including producer lateness.
- `MaxBacklog`: highest observed submitted-minus-processed count, including the processing item. All modes must drain to zero.
- `DrainMs`: last producer submission to completion of the final calculation.

All frames are checked against contiguous original rows and nondecreasing original nanosecond timestamps. Final session, pending decision, monitor and trade output must equal an independent unpaced reference. WAL rows must match serialized original frames byte for byte in order. WAL recovery from the same checkpoint must reproduce the reference state hash. `verify.py` independently checks recorded rows/nanoseconds/ordinals, all four accepted policy IDs, counts and final hashes.

## Actual intake/actor/database measurement

The opt-in `Category=EsDailyRecordedBurst` integration test reuses the isolated real published four-policy catalog fixture. It feeds the worst recorded 1,732-trade second into the production `EsDailyNativeIntake`, journal, session actor/NATS and PostgreSQL path, in batches capped at 64 as in the upstream ordered runtime. It does not wait for a preceding actor commit before offering another batch. It uses a controlled clock and translates the recorded relative prices to the fixture's 6,000 starting price. Relative price movements, sizes, order and interarrival offsets remain unchanged. This is a load test with labelled synthetic prerequisites, not a historical trading/P&L replay.

Every committed `EsDailyFramesObservedEvent` is read by its exact stream and command identity. Source IDs, ordinal, price, size and nanosecond timestamp must match every submitted record. Commit observations come from polling the real authoritative session read store: **latency and pending backlog include polling/read observation delay and are conservative observations**, not nanosecond commit timestamps. A new empty host and catalog setup is outside the measured burst. No broker fills are invented for this measurement. The upstream market-feed/native-ITI owner, risk workflow and order/fill path are outside this boundary.

The test is skipped unless `IFM_ES_DAILY_BURST_SOURCE` is supplied. It uses isolated test infrastructure and does not publish parameter sets into Development.

## Reproduce locally

Run from the repository root with the installed NumPy research Python interpreter:

```powershell
$researchPython = 'C:/Users/basil/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
& $researchPython research/EsDailyBurst/prepare.py
dotnet build research/EsDailyBurst/Runner/Burst.csproj -c Release -o D:/CodexBuilds/IFM-es-daily-burst-20261212
dotnet D:/CodexBuilds/IFM-es-daily-burst-20261212/Burst.dll
& $researchPython research/EsDailyBurst/verify.py

$env:IFM_ES_DAILY_BURST_SOURCE = 'C:/repos/IFM/.test-results/es-four-strategy-bursts-20261212/actor-source.json'
$env:IFM_ES_DAILY_BURST_OUTPUT = 'C:/repos/IFM/.test-results/es-four-strategy-bursts-20261212/actor-results.json'
dotnet test TomasAI.IFM.Domain.Trade.IntegratedTests/TomasAI.IFM.Domain.Trade.IntegratedTests.csproj -c Release --artifacts-path D:/CodexBuilds/IFM-es-daily-four-20261211 --no-build --no-restore --filter 'Category=EsDailyRecordedBurst'
& $researchPython research/EsDailyBurst/verify.py
```

Build the integration project first when its sources change. The benchmark currently references the existing local compiled integration dependency directory and the historical indicator replay oracle DLL. Those paths and the full local archive are prerequisites; no download is attempted. Keep compiler/other benchmark workloads out of the timed interval for controlled hardware comparisons. Every WAL rerun gets a new journal directory; result JSON is replaced with the latest complete run. Per-tick JSON and recovered hash evidence reside in `.test-results/es-four-strategy-bursts-20261212`.

The previous 5.66–10.46 second measurement was **triggering input to durable emulator opening-order acceptance**, not order-to-fill latency. The separate execution-delay P&L study uses estimated fill delays. Neither constitutes measured IBKR submission-to-fill latency.
