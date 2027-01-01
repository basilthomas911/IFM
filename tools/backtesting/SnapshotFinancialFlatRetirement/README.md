# Isolated pre-dispatch-flat retirement

This cold, financial-only tool retires one unused standing grant after an isolated backtesting host fails before creating any intent or submitting any order. It does not run the strategy, subscribe to NATS, create capital, issue an order, edit financial rows directly, or qualify full crash recovery.

The binary requires the original v6 financial19 roster `7b0a66d6faeee73b4ba75a095e8e47c8ed37d54aafa1f7d971b86f7ffdf162c4`. The original host PID and start time must be physically excluded before `--execute`. `--author-at` and `--validate` are read-only against financial resources. The packet and all outputs must use fresh paths and appropriate private filesystem permissions.

1. Qualify the normal primitive on an explicit disposable PostgreSQL fixture first: `EsDailyStandingGrantIntegrationTests.LostBrokerFenceReplyResumesTheSameDurableRequestAndReleasesOnlyTheFlatReconciledGrant`; also retain the working-order rejection coverage. Set `IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION` explicitly to the isolated fixture. Never use the fixture's fallback database.
2. Author a pinned packet while the original host remains available. Supply its actual failure business timestamp, not current wall time:

```powershell
dotnet <tool.dll> --author-at <host-config.json> <failed-output.json> 75640 2026-11-09T14:32:58.2924488Z <fresh-private-packet.json> <original-live-ledger.json>
```

3. Review the packet's original run, grant, process/start identity, unchanged financial19 dependencies, accounting profile, exact cash, command and ledger pins. Validate without effects:

```powershell
dotnet <tool.dll> --validate <packet.json> <packet-sha256> <fresh-validation.json>
```

4. Parent orchestrates normal host stop, preserves failed results/audit and verifies the exact original process is gone. This is not permission for the child tool to terminate any process.
5. Parent executes the exact packet once:

```powershell
dotnet <tool.dll> --execute <packet.json> <packet-sha256> <fresh-output-directory>
```

Execution repeats the no-dispatch and scope checks, reads complete broker coverage, then calls the existing `EsDailyStandingGrantRetirement.RetireAsync`. The normal primitive commits its retirement request, fences/releases the broker and retires the grant with balanced capacity. The tool verifies cash unchanged, pending encumbrances zero, all held/working/position capacity zero, broker flat and exclusive ownership released.

If a check or effect fails, preserve the packet, ledger, database and outputs. Do not retry blindly after a partial retirement changes the original ledger pin. No success or ordinary lifecycle pass is claimed until `retirement-completed.json` exists and independent readback agrees.

Focused rules tests cover original live-process rejection, process-start identity, exact run/account scope, single startup grant, zero broker material records and all pending dispatch/capacity blockers. These tests do not themselves constitute the PostgreSQL retirement qualification.
