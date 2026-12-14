# Backtesting shell startup protocol — version 1

The two public VS Code choices remain Backtesting and Development. Backtesting opens only the mode-selecting Rust UI. Its preparation builds the launcher/UI and prepares a Release Research runner only when missing or explicitly requested with `-RefreshResearch`; it neither prepares nor starts Application infrastructure. Existing full-stack preparation/debugger helpers remain internal. `Start-IFMBacktesting.ps1` now selects this shell by default; `-Application` explicitly selects its original full-stack startup path.

## Shell and Research

`Backtesting.Launcher --shell ABS_HOST_CONFIG ABS_DOTNET` reads only presentation paths from the configuration. It does not read credentials, infrastructure evidence, tokens or application stores. The shell passes an OS environment allowlist plus:

| Environment key | Meaning |
| --- | --- |
| IFM_RUST_UI_MODE | backtesting |
| IFM_BACKTEST_SHELL | 1; UI must not eagerly connect to Application |
| IFM_BACKTEST_APPLICATION_LAUNCHER | Absolute prepared Launcher.exe |
| IFM_BACKTEST_APPLICATION_CONFIGURATION | Absolute host configuration |
| IFM_BACKTEST_DOTNET | Absolute dotnet executable |
| IFM_BACKTEST_DISCOVERY | StateRoot/control/host.json; use its existing identity fences |
| IFM_RESEARCH_RUNNER | Configured absolute ResearchRunnerExecutablePath, otherwise StateRoot/launcher/Research/release/TomasAI.IFM.Application.Backtesting.Research.Runner.exe |
| IFM_RESEARCH_ROOT | StateRoot/research; each run requires a new unique output directory |
| IFM_RESEARCH_CONFIGURATION | Optional explicitly configured ResearchConfigurationPath; never substitute Application configuration |

Research uses `RUNNER --configuration ABS_RESEARCH_JSON --output ABS_NEW_DIRECTORY [--no-charts]`. It reads atomic `snapshot.json` at physical one-second presentation cadence and terminal `result.json`; Stop creates `stop.request` in that same owned output directory. Missing Research configuration/runner is unavailable, never an Application fallback. Research children must receive a capability-free environment and only their own configuration/output paths.

The shell holds no Application lease. Standalone file-only Research may coexist with Development; Application and Development remain mutually exclusive. Switching the visible workspace sends no lifecycle command and does not redirect an existing run.

## Explicit Application start and shutdown

On an explicit Application Start, UI invokes `LAUNCHER --start ABS_HOST_CONFIG ABS_DOTNET --no-build --external-ui`, setting `IFM_BACKTEST_EXTERNAL_UI_PID` to its own PID. The existing launcher acquires the original preparation/session lease and transfers it to the normal control host. It captures the UI PID/start ticks/path, verifies the configured UI executable, then passes that exact identity to Host. The host independently validates it before reading credentials. `--external-ui` suppresses only duplicate UI creation; normal admission, resources, controller, worker and stop/join safeguards remain unchanged.

The UI retains its Application launcher child and uses normal authenticated control discovery. Application Stop and host Stop keep their existing distinct meanings. Closing the external UI selects the host's existing coordinated controller shutdown; no external UI process is added as an owned child that would prevent the host releasing its lease. Conversely stopping Application does not kill the mode-selecting shell. Tab switching never stops either mode. Failed or unavailable Application startup remains visible, and Development is never stopped automatically.

This document defines the integration contract, not completed B1/B9 acceptance. Actual compiled shell/runner/UI startup, graceful Research cancellation, external-UI shutdown, fresh rerun and Development regression qualification remain required before promotion. Existing Application P0–P9 remain independently qualified or pending.

## Authenticated Application ownership binding

Discovery keeps Version 1 and its original fields. Optional `LaunchOwner` and `ExternalUi` contain `{ProcessId, StartedUtcTicks, ExecutablePath}`. `LaunchOwner` comes only from the authenticated parent of a validated, committed handle transfer. Direct/legacy acquisition has no such proof; null fields are omitted. A new shell must match these identities to its retained launcher child and its own process, verify the live Controller and configured endpoint/token path, and freeze the binding. Missing proof never permits adoption of an existing controller.

Every bound shell request sends `X-IFM-Backtesting-Stack-Owner`. Host compares it to its current lease before dispatch; invalid/mismatched values return 409. The existing bearer capability remains mandatory. Legacy callers may omit this header.

Shell host Stop additionally sends `{expectedStackOwnerToken, expectedController}`. Both must match the current owner or Stop returns 409 without stopping anything. Existing authenticated empty-body/`{}` requests remain valid; the 65,536-byte cap remains unchanged. Before positive readiness, retain the child/window rather than stopping a controller from arbitrary mutable discovery. The owner header also protects against a replacement server binding the same port with the same persistent bearer token.

## Preserve originals before successor reset

Use the repository's [Application originals collector](ORIGINALS-PRESERVATION.md) after an actual successful joined trading report. Its supported command is `python scripts/Backtesting/Collect-BacktestingApplicationOriginals.py`; qualification-directory helpers remain historical evidence, not the delivery entry point. Failed/Stopped/NoTrade or unjoined runs are not accepted by this success-only collector: hold reset and follow the separately reviewed diagnostic-preservation procedure. Collection never starts/stops/resets a controller or changes the shell's ownership rules.
