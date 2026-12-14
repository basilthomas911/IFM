# ES/Daily Research runner

This is a file-only deterministic simulation host of the owning C# strategy,
indicator and position-monitoring calculations. It does not start actors, NATS,
application databases, providers or a broker. Simulated fills are not Application
accepted executions. The Application Backtest retains those responsibilities.

Build in Release. The target framework remains net10.0; installing SDK 11 does
not require changing the application target as part of this feature.

```powershell
dotnet build TomasAI.IFM.Application.Backtesting.Research.Runner/TomasAI.IFM.Application.Backtesting.Research.Runner.csproj -c Release
& C:/repos/IFM/TomasAI.IFM.Application.Backtesting.Research.Runner/bin/Release/net10.0/TomasAI.IFM.Application.Backtesting.Research.Runner.exe --configuration E:/IFM/Backtesting/research-inputs/configuration.json --output E:/IFM/Backtesting/research/my-new-run
```

Both arguments must be absolute. The output is new, or may contain only the
exact configuration file supplied by the UI. Reusing completed/failed output
is rejected. `--no-charts` suppresses series in the live display snapshot;
strategy inputs, metrics, final results and retained day pages remain unchanged.
Create `stop.request` in the owned output directory to request a graceful stop;
Ctrl+C also requests cancellation. A stopped run remains partial and is never
relabeled Completed. Restart uses another output directory; checkpoint resume
is not exposed.

## Input contract

`ResearchConfiguration.cs` is the version-one canonical JSON contract, using
camelCase names. Unknown fields, unsupported policies/instruments, negative
costs, insufficient calendar coverage and ambiguous sessions fail admission.
The first implementation supports the existing original asymmetric detector
and the three frozen ES/Daily policies. It does not introduce retuning.

- `startDate` and `endDateInclusive`: scored CME value-date range.
- `calibrationStartDate`: at least the prior six calendar months, with enough
  preceding input/seed bars to initialize real EMA/ATR before eligible sessions.
- `expectedSessions`: independently declared calendar/coverage schedule with
  `date`, `eligible`, `earlyClose` and `expectedRows`. Files must cover it; an
  omitted calibration session/month cannot silently shrink the guard sample.
- `files`: ordered local absolute paths, SHA-256, actual ES expiry, session
  metadata, and optional per-session hashed warmup CSVs. The verified file
  handle is held and rewound for replay; a later reopen cannot reinterpret the
  identity. Each eligible session must match its declared row count and finish.
- `EsTrades16.v1`: little-endian int64 event nanoseconds, int32 price in quarter
  points, uint32 original trade size. Equal event timestamps retain file order.
- `EsSecondBars32.v1`: little-endian int64 interval-start nanoseconds; int32
  open/high/low/close in quarter points; uint64 volume. The event is available
  at interval end. Bar and tick results must remain separately labeled.
- Optional `marketCalendar`: absolute frozen JSON `path` and `sha256`, covering
  the replay and warmup years. The published CME Globex Equity schedule is
  supplied to the owning CME calendar. Only exact declared session-boundary
  gaps preserve indicators; unexplained outages reset them. Omission selects
  the explicitly identified legacy ordinary-break calendar, not inferred holidays.
- `sourceLineage`: `RawWithInitialBarCalibration.v1` or
  `CompletedSecondBars.v1`. Calibration may use the explicitly declared earlier
  bar coverage before raw coverage starts; no overlapping handoff is accepted.

Warmup CSV columns are the recorded five-minute bar start/end, OHLC, availability
metadata and last market-event timestamp in the existing archive layout. Rows
must be valid, ordered, nonoverlapping five-minute bars with the last event
inside the bar. Indicators use owning EMA/Wilder ATR accumulators and simulated
close-plus-one-second availability. Missing scored RTH readiness fails the run.

`scripts/Research/Prepare-EsDailyResearchInputs.py` converts the existing local
research price/size archives to this contract. It accepts explicit paths for the
old input plans, coverage metadata and size archives. It does not import saved
wave outcomes or fitted guard cutoffs. A contract spanning the first raw session
is clipped at that exact boundary; its earlier calibration portion is retained.
The preparation receipt preserves original/prepared hashes and its own source
hash. NumPy is required; CSV size alignment additionally uses pandas. Already
installed local packages can be selected with `--python-packages`.

## Execution and accounting

Initial sizing is fixed contracts and one combined open ES position. Margin and
the Application risk pipeline are not simulated in this version and are labeled
as unavailable coverage. Capital is the return denominator, not an assertion of
broker margin sufficiency.

The execution rule is next eligible recorded trade, with stops at the observed
price (gaps are not filled at an unavailable ideal stop). Stop precedes target
when the ordered observation triggers both. Native extension exits use the
actual shared detector output. Position monitoring starts at the simulated fill.

Slippage is either `InFillPrice` (already reflected in execution prices) or
`SeparateCost` (archived compatibility convention). It is reported in both cases
and charged once. Commission per side and an optional dated schedule are frozen
in the configuration. No current broker fee is inferred. The archived comparison
profile explicitly uses one tick per side and its existing 2.25/2.24 schedule;
it is a historical research convention, not a live fee promise.

The six-month guard and preceding eligible-session failure context are generated
in chronological order from completed observations. Only prior sessions are
available to each decision. Training/context trades never enter the scored P&L.

## Outputs and optional viewer

- `identity.json`, `engine-references.json`, `configuration.json`: immutable run,
  input/configuration and exact C#/domain calculation identities.
- `snapshot.json`: atomic one-physical-second latest display publication, with
  a final terminal publication. Serialization runs on a bounded latest-value
  observer; replay never waits for the viewer.
- `result.json`: complete final simulated trades, metrics, daily equity,
  period/policy attribution, timings and explicit coverage qualifications.
- `simulated-fills.jsonl`: buffered original simulated fill journal, fees once.
- `iti-and-position-markers.jsonl`: full actual detector DC/extension and
  simulated entry/exit marker journal.
- `chart-YYYY-MM-DD.json`: bounded retained day detail with run/config/source/
  engine identity, ordered price/equity extrema, owner-calculated P&L, day metrics
  and markers. These are display
  reductions; exact metrics are computed from the full ordered observations.
- `generated-context.json`: generated history/guards for independent audit.
- `failure.json`: typed terminal failure where the output remains writable;
  snapshot failures do not replace the originating replay exception.

Whole-range and per-day chart sampling preserves first/last and intrasecond
price/equity extremes, including equal-timestamp source ordering. It does not
change strategy inputs or determine drawdown. Owner-published closed/marked P&L fields use the frozen capital denominator;
the UI does not infer their value from the chart. The UI can browse retained day
pages after the child exits, with explicit missing/partial coverage.

Year/month/day metrics use the combined portfolio's beginning-period equity.
Per-policy metrics attribute the trades selected by the combined capacity rule
to each policy using its configured capital denominator; they are not separate
independent-policy reruns. Complete eligible no-trade days contribute to daily
returns. Open positions have no final win/loss outcome. Missing margin history,
insufficient daily history and zero variance are unavailable, not zero values.

## Verification and performance

Use `scripts/Research/Verify-EsDailyResearchParity.py` with an explicitly frozen
reference hash for trade-by-trade comparisons. A matching total P&L alone is
insufficient. Research parity does not qualify Application emulator behavior.

Measure Release input preparation, replay and finalization separately; include
data hashing in replay timing and disclose whether inputs were already prepared.
Report exact observations, selected date range, CPU, allocations, peak memory,
UI/headless settings and any competing work. One month cannot establish a
multi-year speed guarantee. Rust engine work remains conditional on the measured
C# result and requires complete event/trade/metric parity before selection.

### Measured local corpus (December 2026 qualification)

The calendar-qualified December 2024–November 2026 prepared-input Release run
processed 245,532,020 records, including prior calibration bars, in 21.491 minutes.
This meets the multiple-year under-one-hour target for that local corpus. Its 359
trades and $23,961.20 net include the explicitly disclosed calendar-continuity
changes from the older frozen reference; that old-reference comparison is not an
exact-parity pass. The independent audit reconciles fills, context and metrics.
The separate December 2022–November 2024 completed-second-bar run took 5.178
minutes; bar and raw-trade results are not interchangeable.

Three paired prepared December 2024 runs with identical input, configuration and
engine identities produced exact business-result parity: 13,968,938 records,
18 eligible scored days, six trades, twelve fills and -$202 net in every run.
Median runner wall time was 71.126 seconds headless versus 74.268 seconds with the
actual Rust UI visibly rendering charts: +4.417%. The paired overheads were
+2.962%, +4.384% and +5.627%; the target is <=5% **median**, not a bound on each
trial. Runner CPU, cumulative managed allocations and peak working set are
reported separately from the viewer's OS process costs. These are prepared-input
measurements on the current machine, not cold download/conversion times or a
clean two-year UI overhead benchmark.

Exact local evidence and the reproducible file-only parity audit are retained in
`E:/IFM/Backtesting/qualification/20261206/research-clean-viewer-performance-and-parity-v1.json`
and its named audit helper. Research simulation results do not certify the
Application emulator or the pending genuine full-day acceptance test.

A separate complete conversion without prepared-file reuse took 85.949 seconds
process-to-exit (83.969 seconds inside the receipt's conversion interval). It
regenerated 499 raw files and the clipped calibration file, retaining two already
canonical original bar inputs. Every one of the 502 referenced file hashes and
all semantic settings/session declarations matched the qualified two-year run.
This is local archive conversion with uncontrolled OS cache and disclosed
concurrent qualification work; DBN decoding/download and a joint cold-cache
conversion-plus-replay measurement are not claimed.
