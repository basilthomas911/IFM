# Isolated NATS 3.0.1 candidate fork

Pinned upstream commit: `8405853a0b30c16d487755d47d12782ea5379dd8`. The immutable upstream source inventory and archive SHA are in `upstream-source.json`; upstream license and public signing key are retained. No installed NuGet package contents or normal development project are patched.

Run from the IFM candidate checkout:

```powershell
python tools/backtesting/sdk-forks/nats-3.0.1/sdk.py verify
python tools/backtesting/sdk-forks/nats-3.0.1/sdk.py build
python tools/backtesting/sdk-forks/nats-3.0.1/sdk.py patch
```

`fetch` restores missing upstream files only from the pinned archive and refuses to overwrite changes. `patch` emits reviewable unified source changes. Candidate project files compile unchanged upstream files plus selected overrides, use the original strong name/version and never publish packages. Build outputs are under `.artifacts/w10a/sdk-fork`.

The optional process-wide `NatsBufferOwnership.Install(INatsBufferBudget)` must run before any connection/buffer allocation. With no installed owner, normal buffers and channel options retain upstream behavior. With an owner, exact arrays reserve allocation capacity before growth; public escaped raw copies retain weak-key lifetime credits until actually unreachable. SDK-owned memory rentals retain credits through their existing Dispose/Return ownership contract. A returned/disposed pooled buffer may no longer be used by the caller. Global queued-item leases cover Core/JetStream payload channels, reply correlation, writer command metadata and event retention. Producer admission happens before serialization. Incompatible custom pools/channel overrides fail closed. Normal application-owned decoded DTOs, original caller-owned inputs and outbox codec copies remain separate memory owners.

Runtime adapter is the NEW `MessagingInfraV3/SupervisorNatsBufferBudget`, installed before normal DI. Existing receive/copy/channel work retains byte-budget authority through hard cleanup deadline; new producer/connection/subscription/reply owners require admission. Root-owned established cleanup scopes allow bounded existing shutdown/drain work without reopening strategy admission. Do not treat the adapter as business authorization; normal CaseAccess/domain fences remain authoritative.

**Qualification pending:** source implementation and exploratory component probes do not grant startup, financial lifecycle or SupervisionReady. Final exact-owner pressure, retention, fault and compatibility evidence must be recorded after source freeze. Frozen W04 and W10 source freeze v1 remain separate.
