# Development restart and ES/Daily activation verification

December 6, 2026, approximately 07:40 Eastern.

**The development stack was restarted successfully. The three new ES/Daily strategies were not activated: their genuine calibration history and initial publications are absent from the development store.** Isolated emulator qualification from December 5 did not provision this store.

## Restart and readiness

- Server Manager PID 867740, API PID 863416, native market-data host PID 855772, scheduler PID 864072 and Rust eGui PID 708856 were observed running after the managed restart.
- `/health/launch-ready` returns HTTP 200 / Healthy. Persisted StartApplication completed in ScheduledStopped state: eight activities satisfied, zero failed or skipped.
- Actor diagnostics report Green, 221/221 actors running, zero queued messages and failures at the captured observation.
- Indicator audit at 07:36:59 Eastern reports 64/64 ready for December 4, with no failures. Stored ES20261218 five-minute EMA20/50/200 and Wilder ATR14 observations are warm and valid; the latest as-of is December 4 at 21:59:59.635726 UTC. EMA values are approximately 7,299.9948 / 7,307.1466 / 7,338.4704; ATR14 is 7.2784 points.
- The exchange session is closed. GLBX futures, XCBF futures and GLBX options report Idle, with no recovery attempts. This verifies closed-session infrastructure readiness, not fresh live tick delivery or a new session's causal EMA/ATR cohort.
- One startup warning remains: official Treasury warmup reports TreasuryStale. The restart is not represented as completely warning-free.

## Activation prerequisite findings

Read-only actor queries confirm the portfolio, strategy, failure-filter and morning-guard schemas are registered and editable. Each returns an empty version list. PostgreSQL read-only inspection independently finds zero ES/Daily streams, zero published ES/Daily versions and zero assignments.

The deployment saga requires genuine completed prior-six-month history and verified actor source receipts to calculate and publish its immutable guard. Initial December calibration therefore needs June–November 2026 history. Research replay files and scalar quantiles are not committed development actor receipts; synthetic integration fixtures cannot be substituted.

The strategies remain unassigned and unactivated. No execution switch was enabled to bypass these prerequisites. Completing activation requires a genuine archive-to-actor history bootstrap, exact workflow-bound publications, the intended emulator account/fund/portfolio assignment, and deployment-saga activation followed by execution-setting and fresh-session cohort checks. This is an operational prerequisite beyond the passing isolated implementation qualification, not a claim that activation succeeded.

## No-paid-data enforcement and checks

Development now sets `AppSettings:Databento:HistoricalMaximumCostUsd` to zero. A provider-boundary decorator checks the current estimate immediately before direct range acquisition or batch submission, independently of larger caller budgets. Positive or invalid negative estimates fail before the inner acquisition method is called. Both the API's legacy provider registration and the native market-data host honor this setting; the new native host loaded the development profile during restart.

Eight focused fake-provider regressions pass, covering free/positive/negative estimates for both acquisition methods, a price change after an earlier free estimate, and cancellation. Their initial build compiled successfully but the unrelated legacy native-package target failed because its expected Visual Studio 2026 C++ installation was missing. Running the freshly compiled managed-only tests with `--no-build` passed 8/8; these tests do not call the native DLL or provider network. The API and new native-host packages built successfully and ran with the guard. Existing Rust dead-code warnings remain visible.

No paid history was purchased, no live order was sent, and this verification submitted no orders or activation commands. Existing business history was preserved.

Detailed diagnostic snapshots and the read-only parameter probe are retained in `.test-results/es-daily-three-strategy-implementation/development-restart-verification.json` and its companion `development-*.json`/logs.
