# Established PostgreSQL ownership component

`FinancialEstablishedPostgres.CreateVerifiedAsync` takes the actual sealed normal `PostgresEventTransaction`, original supervisor, exact resource request, installed original worker protocol and business clock. It constructs ONE shared finite physical transaction gate and verifies that same source through a paired `SnapshotBoundPostgres`. An existing admission wrapper cannot masquerade as the raw source. Generic `SnapshotBoundPostgres` is unchanged.

`SourceProof` is an owner-issued sealed source/transaction pair with an internal constructor. `Transactions` is the exact financial owner; `Validate()` checks original control/run/generation/clock and actual database verification. This is database identity proof, not financial readiness or broker permission.

Before seal, the closed runtime registers its ACTUAL active source/broker-callback/monitor/reconciliation task via `RegisterOriginalWorkAsync`. Original IDs cannot be rebound; new-entry/startup effects cannot be registered. The SAME task is tracked by the original supervisor. Current tests use explicitly controlled tasks/protocols, not actual financial owners.

`RunRegisteredWorkAsync` scopes local work. `BindCurrentEstablishedFrameAsync` binds a genuine current frame to its permit across actor/transport boundaries. The runtime must retain that lease until actual causal descendants drain and qualify NATS propagation. Merely supplying a frame ID is not that proof. Missing/foreign/completed work cannot acquire established permission.

Ordinary operations keep new-admission checks and cancellation. Registered I/O uses the original cleanup token and per-I/O deadline, even if already running when entries seal. Post-seal I/O consumes ONE original cleanup deadline; subsequent work cannot reset it. Timed-out physical tasks stay tracked and block disposal until joined. No financial delegate retry is added; normal transaction modes/confirmed-rollback handling remain intact.

This authorizes I/O, not arbitrary order execution. Normal dispatcher/control/single-actor entry and close authorization must remain active. Callbacks must use their cleanup cancellation, not a cancelled entry token. No outage/exit-recovery guarantee or strategy replay is introduced.

Readiness, ordinary and established routes share the same raw transaction/connection-string pool and finite writer/observer reservations. No second pool, larger profile or refreshed budget is created. `AdmissionVerificationSource` remains admission-only: financial source writers must use `SourceProof.Transactions` after seal, through a typed proof overload where needed.

Physical delegates start only after the SAME actual task has reserved capacity in the original supervisor. Cleanup reuses that task instead of consuming a second slot. Saturation before/after seal starts no extra delegate and retains the original failure/join state.

Twenty-two controlled ownership/pool guards pass, zero skips. No actual PostgreSQL verification, broker/ledger operation, actor startup or full financial lifecycle ran. Actual DB identity, normal persistence, callback/frame ownership, no-new-entry enforcement, commit/join and root installation remain separate SP11c/SP12b gates. DR1/SB1 remain unchanged.
