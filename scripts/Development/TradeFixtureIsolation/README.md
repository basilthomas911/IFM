# Synthetic TradeFlow storage fixture isolation

This offline tool repairs and isolates the legacy projection-only fixture 759053.
It is not a financial reconciliation or a general trade migration tool. Stop the
development stack before running it. The source must be the local development
database, or an isolated `ifm_storagetradeflow_` regression database. The destination
must be a distinct local `ifm_fixture_archive_` database created by the operator.

Set `IFM_FIXTURE_ISOLATION_SOURCE` and `IFM_FIXTURE_ISOLATION_ARCHIVE` to connection
strings without credentials. The host's existing credential provider resolves
credentials; they are never included in receipts or output.

Run the built tool with `--output=<evidence-directory>` to preview. Review the
original rows and evidence hash in `isolation-preview.json`. Apply with the same
output plus `--apply --expected-hash=<preview EvidenceHash>`.

The tool requires the original synthetic ES contract, `TradeFlowStorageTests`
origin, matching manual opening fill and complete trade identity. It refuses a
financial book, accepted Portfolio order, event stream or unrecognized scoped
projection. It copies all original rows to the archive and records their exact
JSON (including binary payloads) in a hash-verified receipt. The corrected archive
trade, order and execution use multiplier 50. Its position matches the actual ES
opening execution; an old route-test NQ/closed row cannot invent an exit fill.
Original fills and history rows remain unchanged, with new correction revisions
and history rows added. The archive has no live subscriptions or broker activity.

Only after the archive commits and its corrected payloads and original history
verify does a source transaction detach the fixture projections and record the
archive receipt. A failure before source commit leaves the complete source intact.
Retry uses the existing archive and operation; it cannot create another correction.
Preserve the archive database and evidence directory. They contain the original
history, not disposable test output. After verification, the dedicated archive can
be made read-only with the PostgreSQL `default_transaction_read_only` setting.

Regression coverage is in `TradeFixtureIsolationTests` and `TradeFlowStorageTests`.
Those tests always use a dedicated PostgreSQL container and unique database;
they never target port 5432 or development data.
