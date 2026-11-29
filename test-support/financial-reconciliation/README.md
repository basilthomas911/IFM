# Repeatable account reconciliation

Run from the repository root:

```powershell
./scripts/Verification/Test-AccountReconciliation.ps1
```

The runner creates isolated PostgreSQL/NATS infrastructure using the existing
domain integration fixture. The test rejects development's PostgreSQL port and
database name. It uses an in-memory emulator store with an explicit test scope;
there are no live-provider subscriptions, development-data writes, or UI restarts.

`scenario.json` is a synthetic, self-contained replay of the verified amounts:
11 trades (6 open, 5 closed), 62 opening/closing fills, three Funds, 15 net contract
positions, $1,004,677.20 cash, -$452.50 realized P&L, $40.30 commissions,
-$3,580.00 unrealized P&L, and $995,927.20 marked account value. Contract names
have a `SIM-` prefix. Retained expiry marks may be zero; those marks are never
submitted to the emulator as executable quotes. The scenario contains no
credentials, provider identities, or development account configuration.

The integration test sends each fill through the emulator and the actual broker
accounting model/ledger stores. It checks posting replay, account reconstruction
from journal entries, balanced journals, independent expected per-trade P&L,
netted contract quantities, emulator restart, and cancellation/expiry of a real
$5,945 working reserve. It reads balances and reports over NATS and loads the
managed UI report model. Both reserve paths must return available funds to cash
without adding executions or commissions.

The test exports typed, compressed C# MessagePack payloads to
`.artifacts/account-reconciliation-tests/contracts-<run-id>`. Rust consumes that exact run's
payloads, constructs the real financial panel and renders it with egui_kittest.
It checks cash, realized P&L and fee widgets while switching Funds, empty
Reservations grids, mixed-Fund rejection, unavailable balances, typed position
quantities, multipliers and lifetime net P&L.

For a standalone Rust run, checked-in payloads from a passing integration run are
in `TomasAI.IFM.UI.Rust.eGui/tests/fixtures/reconciliation`. Refresh them explicitly
with `-UpdateRustFixtures` after reviewing a deliberate scenario/contract change.
Ordinary runs use their freshly generated evidence and do not rewrite baselines.

```powershell
cd TomasAI.IFM.UI.Rust.eGui
cargo test --locked --lib account_reconciliation
```

The expected amounts are independent assertions, not recalculated golden values
that silently approve a changed multiplier, missing projection, doubled realized
P&L, missing commission, or stale reserve.

## Continuous integration

`.github/workflows/account-reconciliation.yml` runs on demand through GitHub
Actions → Account reconciliation → Run workflow. Pushes and pull requests do not
start it automatically. The Linux integration job owns disposable PostgreSQL, NATS and
Scylla containers and must pass both reserve cancellation/expiry cases. Its 21
typed contract files are uploaded and consumed by the Windows Rust job, which
must pass all three UI tests against those fresh contracts. Windows also checks
the standalone committed fixtures. Neither job requires development credentials
or an interactive desktop session. Logs and TRX results are retained for 14 days,
including on failure; the financial fixtures are synthetic.

To reproduce the job handoff locally, use a new contract directory for each run:

```powershell
./scripts/Verification/Test-AccountReconciliation.ps1 -Stage Integration -EvidenceDirectory .artifacts/ci-reconciliation/integration -ContractDirectory .artifacts/ci-reconciliation/contracts
./scripts/Verification/Test-AccountReconciliation.ps1 -Stage Rust -EvidenceDirectory .artifacts/ci-reconciliation/rust-ui -ContractDirectory .artifacts/ci-reconciliation/contracts
```

The runner rejects missing contracts, an existing integration contract directory,
scenario drift, skipped integration cases and an empty or reduced Rust test
selection. CI never updates the checked-in baselines.
