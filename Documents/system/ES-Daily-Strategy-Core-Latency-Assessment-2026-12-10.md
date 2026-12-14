# ES/Daily strategy-core latency assessment

## Measurement boundary

Measured in Release/net10.0 isolated actor/emulator tests on 2026-12-10. The endpoint is the triggering native input received by the C# intake through the actual emulator ledger's completed durable opening-order save. These tests also complete the automatic closing workflow. This is order acceptance, not exchange execution or a market-data-to-exchange-fill measurement.

No paid data, live orders, Development database writes or Development restart were used. Application Backtesting remains on hold. The fixtures use controlled market input and isolated infrastructure, not production workload distributions. The funding in these fixtures is synthetic; their timings are not evidence that a real account passes its risk requirements.

The test's duplicate preparation lookup is deferred until after the real automatic opening order is durably saved, so that test helper does not compete with the opening being measured. Production preparation, validation, risk, persistence and execution paths remain in the measurement.

## Instrumentation added

- Provider-boundary PostgreSQL connection open/close/disposal and transaction begin/commit/rollback/disposal. Measurements surround the actual awaited provider operation and preserve original cancellation, exceptions, commit ambiguity, disposal order and retry policy. They do not retry operations.
- Logical transaction IDs correlate lifecycle spans. IDs reset on each successful BEGIN because Npgsql can reuse the same transaction object. Disposal records whether an explicit completion was confirmed, exposing possible implicit rollback.
- Shared MessagePack, Newtonsoft JSON and System.Text.Json serialization; NATS encoding/decoding, publish and request/reply. Existing event serialization, cloning and workflow persistence spans remain available.
- Native input delivery/routing, actor processing and actor-stage metrics, including validation, deduplication, replay, execution, persistence and publication. Additional event-parsing and market-condition capture/calculation spans narrow handler work.
- Actual durable emulator ledger save timing, process GC pauses/allocation/CPU, and an independent sampled-runtime capture.
- OTEL registration of Npgsql, PostgreSQL lifecycle, serialization, NATS transport and native-intake sources; PostgreSQL operation metrics. An actual SDK exporter test verifies registration.

Development's existing configuration has logs and metrics enabled but trace export disabled. This investigation uses explicit opt-in listeners in isolated tests. Registering sources does not silently enable full per-query/per-input trace export in Development.

Npgsql can defer BEGIN until its first SQL command. A near-zero begin measurement therefore does not mean server-side BEGIN processing is free. SQL spans are client elapsed time, including provider/network/server response work; they are not PostgreSQL CPU or lock-wait measurements. Commit spans now include provider commit waits that SQL-command spans alone did not reliably cover.

## Four-case component measurement

Evidence: `.test-results/es-strategy-core-profile-v2/`, including `core-profile.trx`, four raw summary/span/meter captures, `components.json`, `sql-families-morning.json` and reproducible `analyze.py`.

| Measurement | Morning bullish | Afternoon bullish fade | Bearish early branch | Bearish late branch |
|---|---:|---:|---:|---:|
| Input to durable opening order | 10,409.66 ms | 5,692.96 ms | 5,070.70 ms | 5,630.88 ms |
| Causally correlated actor handlers | 45 | 45 | 45 | 45 |
| Causally correlated SQL calls | 857 | 840 | 838 | 840 |
| SQL command temporal coverage | 2,463.87 ms | 2,351.60 ms | 2,177.46 ms | 2,328.67 ms |
| PostgreSQL lifecycle coverage outside SQL | 436.26 ms | 425.04 ms | 259.60 ms | 387.84 ms |
| Serialization/cloning coverage outside database | 727.56 ms | 179.29 ms | 158.22 ms | 189.36 ms |
| Actor work/waits outside the above | 5,732.37 ms | 2,543.21 ms | 2,296.40 ms | 2,563.90 ms |
| NATS request/publish outside observed recipient work and the above | 54.00 ms | 23.85 ms | 25.34 ms | 27.24 ms |
| Other traced work/waits | 979.32 ms | 156.97 ms | 140.07 ms | 119.06 ms |
| Outside correlated span coverage | 16.28 ms | 12.99 ms | 13.61 ms | 14.82 ms |
| Process GC pause time, overlapping the rows above | 423.98 ms | 213.09 ms | 204.74 ms | 202.91 ms |

Rows from SQL coverage through outside-correlated coverage partition the wall-clock window using a documented priority assignment. They sum to the measured endpoint, subject to rounding. This is **temporal coverage**, not an exclusive CPU budget or a proven critical-path blocking budget. Concurrent descendants can overlap; their temporal union is counted once. SQL takes precedence over provider lifecycle, then serialization, actor processing, NATS and other spans. Background traces are excluded by causal trace ID. Causally related side work can still overlap foreground processing, so deleting an amount of observed coverage does not imply an equal endpoint speedup.

The first measured case is substantially slower than later cases. This is consistent with process warmup affecting results, but these four different cases are not sufficient to isolate a numerical JIT or cold-start penalty. Detailed profiling adds overhead; do not treat the table as production percentiles.

### SQL, transactions and repeated infrastructure work

The morning trace contains 63 commit spans: 438.75 ms temporal union, 439.95 ms summed elapsed time. The lifecycle row is smaller because some lifecycle spans overlap SQL from concurrent correlated work. Open/begin/dispose spans remain in the raw evidence rather than being inferred from commits. The morning case has 285 connection-open calls, whose union is only 2.31 ms: connection acquisition is not the largest measured contributor on this pooled local setup.

The query fingerprints show repeated work across several layers. The morning trace includes:

| Fingerprint family | Calls | Summed client elapsed |
|---|---:|---:|
| Parameter-related queries | 248 | 395.05 ms |
| Projector bookkeeping | 79 | 542.69 ms |
| Workflow-related queries | 70 | 368.79 ms |
| Event-log queries/appends | 45 | 233.18 ms |
| Stream metadata | 74 | 221.69 ms |
| Financial-related queries | 58 | 93.55 ms |
| Transaction configuration | 62 | 93.38 ms |

These are first-match fingerprint groups, not an exhaustive semantic query classification. A query can reference multiple tables. Fingerprints are bounded and scrubbed; they do not expose parameter values. Summed durations can overlap and must not be added to the temporal coverage budget.

### Messaging, actors and remaining handler work

The morning trace contains 27 request/reply spans covering 5,705.94 ms. That is mostly an envelope around receiving actors and their descendants, not evidence of 5.7 seconds of NATS transport. After subtracting the higher-priority observed work, only 54.00 ms of the disjoint window is assigned to NATS envelopes/publications. That residual still combines delivery, scheduling, unobserved receiver work and waits; it is not a measured wire/network latency.

Actor-stage measurements expose validation, command deduplication, event replay, persistence, publication and handler execution. Execution awaits descendants and is not pure strategy calculation. Likewise, the remaining actor row must not be called C# computation or GC. It can include JIT, dispatch, scheduling, logging, runtime work and awaited operations without a more specific span. Queue measurements lacking causal context are not silently assigned to the opening trace.

The largest morning residual regions, after database and serialization coverage are removed, include workflow realtime handlers, projection/application callbacks, market-condition assessment, trade selection and order composition. The final refinement separately traces event parsing and market-condition input capture versus the calculation call.

The final refinement is saved independently in `.test-results/es-strategy-core-profile-v3/`. Its morning opening/closing test passes. It measured 11,369.06 ms overall, 857 SQL calls and 45 actor handlers. Within that run, seven event parses covered 67.07 ms; market-condition input capture took 9.48 ms and the calculation call took 8.57 ms. The enclosing market-condition assessment took 601.91 ms. These child measurements must not be substituted into the earlier run's budget or treated as a complete decomposition of the enclosing assessment. The remaining assessment scope includes surrounding handling/terminal dispatch and runtime work; it is not all calculation. No exact JIT/CPU allocation is inferred from that difference.

### GC, allocation and sampled stacks

Process GC pauses account for approximately 3.6–4.1% of these traced endpoint windows. They overlap SQL/handler spans, so adding GC pauses to those rows would double-count time. Process allocation and CPU include background activity and cannot be described as per-trade exclusive allocation or CPU.

Earlier matched untraced fixtures recorded 4.89–9.49 seconds input-to-durable-order and approximately 3–4% process GC pauses. Traced and untraced runs are separate executions, so their difference does not establish a precise tracing-overhead percentage.

The independent runtime capture is in `.test-results/es-opening-components-v1/runtime.nettrace`, with sampled stacks and `runtime-summary.json`. It predates the final central PostgreSQL lifecycle expansion. Its 13.43-second opening is a different, more heavily instrumented run and is not substituted into the table above.

On Windows, the available `dotnet-sampled-thread-time` profile samples thread wall time. Exported `CPU_TIME` labels are not exclusive CPU stopwatches: waits, finalizer threads and background tasks appear prominently. Summed sampled thread time can exceed wall time. Profiler-induced `SuspendOther` events are excluded from GC-stop analysis. The capture helps locate stacks to investigate but does not justify assigning the residual handler seconds to GC, SQL CPU, JIT or business arithmetic.

## Regression validation

- Five real PostgreSQL lifecycle integration tests pass: delayed deferred commit, original commit-failure exception, explicit/implicit rollback and pooled-object transaction identity, cancelled acquisition, and a throwing telemetry observer that cannot invalidate a confirmed commit.
- One OTEL SDK source-export registration test passes.
- Shared serialization: 11 pass.
- NATS: 233 pass; 21 explicitly skipped by the existing suite.
- Storage unit tests: 420 pass.
- Market-condition assessment unit tests: 86 pass.
- Four real automatic strategy/emulator opening-and-closing cases pass with central lifecycle tracing.
- One additional morning automatic opening/closing case passes after adding event-parsing and market capture/calculation spans. Together the listed checks represent 761 passing test executions and 21 skipped executions, including this repeated case.

The delayed-commit integration test uses a deferred PostgreSQL constraint trigger with `pg_sleep(0.15)` and verifies the commit span contains that actual wait. This proves the new boundary measures more than command execution. No tests weaken event ordering, audit persistence, risk validation or ledger durability.

## What this says about a Rust core

There is a sound reason to investigate a small resident strategy core: predictable memory use, fewer copies/encodings, direct deterministic state transitions and fewer inter-actor round trips. The earlier isolated C# calculation measurements already operated on a microsecond scale; they exclude the full durable workflow. They cannot be compared directly with the seconds-long application endpoint as a language benchmark.

A literal Rust port preserving 45 actor handoffs, roughly 840 SQL calls and dozens of synchronous commits would retain substantial architectural latency. GC elimination alone cannot explain an order-of-magnitude improvement when observed pause time is approximately 4%. Rust might reduce allocation-driven CPU and tail variability as well, but those gains have not been measured here.

The useful prototype boundary is a resident deterministic input/state/filter/entry/exit/intent loop, with explicit durable intent acceptance and retained idempotency, fencing, risk authorization, history and position protection. Existing native market-data/detector code should be reused where appropriate. Expensive projections and reporting should be evaluated for removal from the synchronous decision path while preserving recovery guarantees. Risk and durable order acceptance still contribute to end-to-end latency even if signal calculation becomes faster.

Compare that design in C# and Rust under identical recorded ordered bursts, initial state, persistence contract, risk rules and emulator endpoint. Verify identical decisions and recovery, then measure warm/cold p50/p95/p99/max event-to-intent and event-to-durable-order, backlog, allocation and CPU separately. A microsecond calculation target is not a microsecond durable-order guarantee. No Rust speedup factor is established by the current evidence.
