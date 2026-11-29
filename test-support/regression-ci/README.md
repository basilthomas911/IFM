# Regression CI inventory

`manifest.json` inventories the regression test sources added or modified in
commit `8450fc901`. The on-demand workflow runs all tests in its 80 .NET test
classes across 15 projects. It fails on skipped cases, an empty result set, or a
required class missing from the TRX results. It includes AssignedFundId and
backend-owned trade actions, real NATS and database integration, broker quote
safety and emulator corrections, financial reporting, VX, indicator seed/warmup,
and workflow routing regressions. Each database fixture owns disposable Docker
resources; test NATS endpoints use a non-development port.

`account-reconciliation.yml` retains fresh C#-to-Rust reconciliation and runs all
Rust UI library tests and the five inventoried integration targets, then executes
both AssignedFundId native desktop scenarios on Windows with a test-owned NATS
server and fixture responder. `regression-tests.yml` also runs the native
market-data Rust library and committed book/ownership/SDK transport targets, and
both changed Python test modules on Windows and Linux. Older native performance
and explicit DLL qualification cases marked `ignore` are not added regressions;
their opt-in status is unchanged. Normal Rust harness output records them.

All three workflows are manual-only. Open GitHub → Actions, select Account
reconciliation, Regression tests, or Live development regressions, and choose
Run workflow. Pushes, pull requests and schedules do not start these workflows.

The two live suites are deliberately separate in `live-regressions.yml`. They
run on the dedicated Windows runner when manually dispatched on `main`.
They require all datasets running and
Healthy, an active provider session, and an accessible Rust UI window. A closed
or idle market is a failing prerequisite, not a skipped or passing live test.
The live suite must execute one controlled recovery case and three backend/UI
cases. Actual account values, saved charts and desktop captures remain privately
under the runner profile; they are not uploaded to this public repository.

Provision the interactive live runner from an administrator-authenticated GitHub
checkout (Git Credential Manager or `GH_TOKEN`):

```powershell
./scripts/Verification/Install-LiveRegressionRunner.ps1 -EstablishedTradeId '<PortfolioId.FundId.OrderId.TradeId>' -Underlying '<underlying futures contract>'
```

The installer verifies the official runner download checksum, requires approval
for workflows from every external fork contributor, registers the dedicated
`ifm-live-development` runner label, and configures startup at interactive logon.
The API/native host and Rust UI must already be running. Windows must remain
logged in for the UI automation; locking or signing out is not a qualified
desktop. Configuration and evidence live in
`%LOCALAPPDATA%/IFM/LiveRegressionRunner`, outside the repository checkout.

To repeat a backend job locally:

```powershell
./scripts/Verification/Test-RegressionSuite.ps1 -Project TomasAI.IFM.Application.TradeBroker.UnitTests
```

NATS-backed jobs require isolated `IFM_NATS_URL`, `IFM_TEST_REALTIME_NATS` and
`IFM_TRADE_ACTION_TEST_NATS_URL` endpoints as configured in the workflow. Add new
regression classes/targets to the inventory when introducing further tests.
