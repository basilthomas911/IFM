# Native source driver component

This nonfinancial component uses the existing `NativeReplayFrameDispatcher`, causal coordinator/barrier and pure initial-history primer. It consumes bounded original raw inputs and copied native publications, routes those publications through the existing normal futures sink, and retains original raw ordinal, provider sequence, native trade cursor and actual Apply/ACK sequence as separate identities. Each retained publication includes the exact 656-byte managed ABI bytes and their hash. These are bounded evidence artifacts, not inline NATS replies.

Initialization holds the genuine opaque primer receipt for the same native epoch, clock and market view. It cannot reconstruct a receipt from a counter. Priming publishes no business callbacks; the existing pure primer supplies the actual private market cut. Failed or unfinished preparation cannot admit business inputs. The component does not claim that native book preparation proves EMA/ATR or strategy history readiness.

The normal adapter emits the captured quote/trade before routing the unchanged publication. An absent independent health receipt remains unavailable (`HealthObserved=false`), while source observation failure is diagnosed without dropping the normal publication. Genuine earlier health, when supplied to the snapshot memory by its owner, retains its original receipt and availability cut. No snapshot creation eligibility gate is introduced.

Run the isolated tests with:

```powershell
dotnet test tools/backtesting/SnapshotNativeFeedDriver.UnitTests/SnapshotNativeFeedDriver.UnitTests.csproj --no-restore -p:BuildProjectReferences=false
```

Tests use controlled managed native epochs and the actual existing C# dispatcher, primer, normal assembler/router and causal work registry. They do not authenticate or run Rust, a native child, PostgreSQL, NATS, the strategy workflow or a financial lifecycle. Explicit preserved references are component dependencies, not an admitted runtime package. `feed-integration-DRAFT.json` remains false-admitted; existing Runtime feed rejection is unchanged.

## Remaining actual integration gates

- Authenticate the owned native process/module/ABI, original archive, Apply/ACK IPC and exact process join under the original physical budget.
- Bind authentic prefix/checkpoint coverage and actual EMA/ATR/bar/cohort, fact-only owner and genuine completion callbacks. Managed detector checkpoints alone are not Rust receipts.
- Bind the independent observed-health owner and the normal published configuration, reference, calendar, Guard/H2 preparation families without per-signal downloads.
- Bind explicit worker source artifacts/session, scoped PostgreSQL/NATS/SDK/access auditing, cancellation and final-cut supervision.
- Prove original raw input to native source epoch/cursor to durable exit-frame association using the committed journal reader; never equate normalized counters.
- Qualify actual four-target capture, shared five-operator C# workflow, persisted audit/projection and nonexecuting collector with independent no-financial-mutation evidence.

ES/VX charts and Market Outlook are separate optional display workloads. This component neither fabricates those inputs nor changes their normal presentation.
