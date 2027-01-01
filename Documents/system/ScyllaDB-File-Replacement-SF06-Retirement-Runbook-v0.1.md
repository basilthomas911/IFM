# SF06 Scylla retirement, backup and rollback runbook

## Subsequent authorized Docker/data removal — January 1, 2027

The user subsequently authorized permanent removal of local Scylla containers, data volumes and images. That removal supersedes the original volume-retention and local-container rollback instructions below. The retired `docker_scylla` volume is no longer a rollback source. Historical qualification evidence, research archives, PostgreSQL/NATS/broker data and frozen baselines remain preserved. See [removal evidence](D:/IFM/Backtesting/ScyllaFileReplacement/Removal-20270101/deleted-resources.json). Disk compaction and post-cleanup checks are recorded in the same evidence directory.

Revision: 0.1. Local ES cutover is executed: Scylla is stopped, restart=no, original volume retained. See [executed qualification](ScyllaDB-File-Replacement-SF06-Qualification-v0.1.md). The audit below records the pre-cutover state and rollback procedure.

## Audited workstation state

On January 1, 2027, the existing `ifm-scylladb` container was healthy and used restart policy `always`, image `ifm/scylla-with-manager-agent:6.2.2-3.4.2`, and external named volume **`docker_scylla`** mounted at `/var/lib/scylla`. Its compose source is `C:/repos/IFM/Docker/ScyllaDb/docker-compose.yml`, service `scylladb`. The manager-agent configuration remains a read-only E: bind mount.

No Windows IFM/TomasAI Development application was running. No established Windows CQL port-9042 connection or container-side established CQL connection was observed. These are point-in-time observations, not proof that a future unqualified client cannot reconnect. The five scheduled tasks matching the broad word `Backup` were ordinary Microsoft Windows tasks; no IFM or Scylla scheduled task was found. `nodetool clientstats` is unsupported by this installed version and was not used as successful evidence.

Scylla Manager, its database, its backup object store, backtest Scylla, restore validation, and the IFM database-backup Development host were already stopped. PostgreSQL and NATS were running. The VS Code Development script has no mandatory Scylla start/check; its optional AWS cutover worker launches only when the separate database-backup host is already running.

Potentially unique ES quotes, options/VX data and old raw/index tables remain in the original volume. File-mode qualification does not prove all old Scylla rows have equivalent archive coverage. Preserve that volume and the dormant adapters; do not delete services' data or rewrite old research manifests.

## Candidate deployment changes

- `Docker/ScyllaDb/docker-compose.yml` puts `scylladb` behind explicit profile **`legacy-scylla`** and sets `restart: "no"`. The external volume declaration, image, ports, mounts and two-minute graceful-stop allowance remain intact.
- `Docker/DatabaseBackup/docker-compose.development.yml` defaults `IFM_SCYLLA_BACKUP_ENABLED` and `IFM_SCYLLA_PORTABLE_SNAPSHOT_ENABLED` to **false**. Existing Scylla backup locations/mounts and opt-in overrides remain. PostgreSQL backup stays enabled by its existing default. No existing backup is deleted.
- Compose validation confirms the unselected default has no Scylla service; selecting `legacy-scylla` retains `docker_scylla` as an external volume. Development backup configuration resolves both Scylla flags false and the PostgreSQL flag true. No container was started by configuration validation.

Environment overrides can still explicitly enable legacy operations. Before a normal ES launch, check the effective environment/configuration rather than assuming a YAML default overrides an old explicit setting.

## Stop gate and exact operations

First qualify the selected ES archive coverage, actual contract/instrument/expiry mapping, valid current-observation admission with explicit historical-coverage limits, relocated restore, compatible source/package set and no active Scylla consumer. Keep Development and IN04 stopped. Save the original container's image identity, mounts, volume name, state and restart policy in the SF06 receipt.

For the existing retained container, a controlled stop uses:

```powershell
docker update --restart=no ifm-scylladb
docker stop --timeout 120 ifm-scylladb
docker inspect ifm-scylladb --format '{{.State.Status}} {{.State.ExitCode}} {{.HostConfig.RestartPolicy.Name}}'
docker volume inspect docker_scylla
```

Use `stop`, not `compose down -v`, `rm -v`, volume pruning, volume deletion, or virtual-disk deletion. If graceful shutdown fails or needs forced termination, retain the container and all data, report the observed state, and do not claim a clean stop. Afterward verify PostgreSQL/NATS remain healthy, no IFM Development process has started, and the external volume still exists. Stopping the service does not reclaim its stored-data disk allocation.

## File backup and restore recipe

Keep the archive root, the native source spool, retained source archives, API `raw-batches`, configuration/catalog and backup destination explicit and distinct. Preserve original archive bytes and root-relative selection metadata. Do not use an active Docker VHDX file copy as a database backup.

The minimum restore set is:

1. Selected immutable DBN files, actual definition files, acquisition receipts/manifests and application source/coverage selection. Keep original research paths/manifests unchanged; new imports select their own sources.
2. Retained IFMRAW source archives with their verified SF03 binary receipts. When preserving stopped source state, also retain the actual spool files, cursor/owner files, `sequence.bin` and required-delivery intent files. Never invent owner evidence or reset sequence state to make a restore appear valid.
3. Published API `.rawbatch` binary files. Their exact epoch/ordinal/digest names and original bytes are required for idempotent re-admission. Pending files are not published observations; preserve them separately for diagnosis if necessary. Lock files represent runtime ownership and are not substitutes for retained data.
4. The existing PostgreSQL backup for business/configuration/derived bars/seeds, and the matching source/package/configuration receipt. File backups do not replace PostgreSQL financial durability.

For an isolated restore, copy only an explicitly inventoried bounded set to a new empty root, verify its original lengths/digests once, change the configured root while retaining relative paths, then run the same file startup/reader. Re-admit each segment in preserved ordinal order and compare original trade/quote identities, multiplicity, timestamps and queried values. Segment UUID filename order is not market chronology: latest observations are selected by actual event/receive time and original tick identity. Re-admission does not extend verified historical coverage across segment rotations or downtime. Do not launch Development, enable financial execution, download gaps, overwrite a baseline or delete the original root to demonstrate restore. Larger source history can remain preserved in place and be tracked as deferred migration.

## Capacity qualification

Observed free space before new SF06 copies: C: **137.94 GiB**, D: **209.46 GiB**, E: **852.76 GiB**. Docker's guest filesystem reported 861,237,571,584 available bytes, but a sparse Docker disk also depends on host D: free space; guest free space alone does not reserve host capacity.

The native recorder retains its existing 16 MiB rotation and 2 GiB new-segment admission behavior. That is not a total archive-size limit. Retained archives and API binary batches are outside the spool budget. `MaximumPreparedRecords` and `MaximumStartupBatches` bound resident/startup admission; they do not implement disk retention or automatic compaction. The binary destination additionally checks configurable `MinimumFreeBytes` before a new publication; the selected configuration reserves 5 GiB. Reaching the floor preserves source data and leaves delivery unacknowledged; it never deletes files. Already-durable identical retries require no new data allocation.

Before cutover, record the exact selected copy/restore bytes, each root's available space and the source spool/backlog reservation. Keep sufficient free space for both original and restored copies during qualification. On any real disk/publication failure, preserve unacknowledged source data, report unhealthy/backpressure and require explicit capacity/catch-up action. Do not delete files merely because they are old or because NATS acknowledged delivery. Any later retention policy must prove replacement coverage and backup first. This runbook does not claim sustained multi-year ingest capacity or an automatic new archive-backup scheduler.

## Rollback

Keep the prior package/configuration receipt and the original external volume. If the new file deployment is not accepted, restore the matching prior application configuration/source/package together before enabling application processes. For the unchanged retained container, the original runtime restart policy can be restored explicitly:

```powershell
docker update --restart=always ifm-scylladb
docker start ifm-scylladb
```

After a future compose recreation, legacy service startup requires explicit selection and existing local artifacts:

```powershell
docker compose -f Docker/ScyllaDb/docker-compose.yml --profile legacy-scylla up -d --no-build --pull never scylladb
```

Neither rollback recipe authorizes starting Development/IN04 or deleting data. Dormant historical/backup tooling that intentionally targets Scylla remains available only by explicit legacy selection. File-mode ES operation must not silently reconnect to it.


## Executed cutover

See [SF06 qualification](ScyllaDB-File-Replacement-SF06-Qualification-v0.1.md): main file defaults and ordinary VS Code preparation are qualified, the retained Scylla container is stopped with exit0/restart=no, and its original volume/mount are unchanged. PostgreSQL/NATS remain healthy. Raw-batch startup rebuilds a bounded latest-observed projection by original timestamps/identities; filename order does not establish continuous historical coverage. No data or volume was deleted.
