# SF03 rolling-file retention qualification

Revision: 0.1. Status: implemented and focused-qualified in `C:/repos/ifm-integration-v24`; not promoted to normal Development. Governing plan: [replacement revision 0.3](ScyllaDB-File-Archive-Replacement-Minimal-Implementation-Plan-v0.1.md).

## Docker and SF01 closure

Docker Desktop was started under the user's instruction, retaining the existing `CustomWslDistroDir` configuration and D: data disk at `D:/Docker/wsl/data/disk/docker_data.vhdx`. Docker server 29.10.1 resumed existing containers. Scylla and NATS became healthy; PostgreSQL completed its own startup data-directory synchronization and recovery, then became healthy without repair or configuration changes. No Windows IFM Development application was started and IN04 remained deferred.

[SF01 inventory revision 0.2](ScyllaDB-File-Replacement-SF01-Inventory-v0.1.md) now includes read-only CQL metadata, physical-size estimates, partition identities and bounded observed endpoints. Evidence is retained at `D:/IFM/Backtesting/ScyllaFileReplacement/SF01-Inventory-20270101`.

- 42 keyspaces and 475 CQL tables were enumerated. These are schema counts, not active consumer counts.
- Active raw keyspace live bytes: 25,135,849,723; backtest raw: 4,944,728,303; legacy MarketData: 1,504,119,495. Physical sizes are not logical row counts or proof of unique data.
- Potentially unique ES quote history, VX/options history and legacy metadata remain in the original `docker_scylla` volume. There were no exports, database repairs, full large-table COUNT scans, data deletions or service retirement.
- Inventory completion does not claim continuous provider coverage or row-for-row equivalence with files. Those migration/restore gates remain SF05/SF06.

## Implemented behavior

The original Rust IFMRAW01 trade/quote recorder remains unchanged. SF03 extends its managed journal reader and background publisher with a retained-file handoff, rather than adding another recorder or routing observations through a database catalog.

1. Complete publication is checked using the original cursor's final record-end offset and ordinal. A NATS acknowledgment alone cannot authorize removal.
2. An inactive source owner is locked through validation, copying, receipt publication and final guarded cleanup. An active owner or snapshot-retention lease prevents cleanup, including a lease acquired while copying.
3. The original sealed segment or valid inactive EOF segment is copied to an archive directory outside the native spool. Original bytes, trade/quote payloads, physical generation IDs and record ordinals are retained exactly. Completed archives are not rewritten to a new raw format.
4. Bounded binary validation, verified copy and a flushed 72-byte IFMRET01 receipt precede archive discovery and source cleanup. Interrupted work retains the spool and can reuse an already verified identical archive. Conflicting/corrupt archives are preserved and reported instead of overwritten. Pending files are not historical inputs.
5. Source cleanup uses only the verified retained-segment handle inside the publisher's final snapshot gate. The old unverified `RemoveCompleted` method is removed.
6. Retained reads validate at open and enumerate through the same immutable file handle and a private cursor. They need no fake `.owner` file or publication cursor and do not alter publication progress. This file-level API is independent of PostgreSQL and Scylla.

`RawFuturesStorageOptions.ArchiveDirectory` selects the archive root. Its default is a sibling of the configured spool directory. Roots cannot overlap or use symbolic-link/junction ancestry; source/archive file aliases are rejected. No active-workstation root or application configuration was changed during qualification. SF05 must bind the intended persistent archive root and connect retained-record payloads to normal historical consumers.

The native 16 MiB rotation behavior and 2 GiB new-segment admission threshold remain unchanged. Archives live outside that accounting; `sequence.bin` is untouched. This is not a newly qualified hard 2 GiB byte ceiling. Retention validation/copy/hash passes run on completed segments in the background publisher; there is no claim of single-pass handoff or a change to the existing native source synchronization latency. No JSON audit or per-tick SQL work was added.

## Qualification

| Check | Result |
|---|---|
| New offline archive-retention cases | 13/13 passed, zero skipped, 636 ms reported run |
| Existing actual publisher/snapshot-lease regressions | 2/2 passed, zero skipped, 621 ms |
| Fresh independent source review |No remaining concrete blocker found |
| Frozen/reference preservation | 259 checked against existing freeze receipts; zero mismatches |
| Existing Docker database/broker health |Scylla, PostgreSQL and NATS healthy |

The 13 offline cases cover exact sealed/clean-EOF retention, original mixed trade/quote payloads, repeated private-cursor reads, broker acknowledgment without archive success, incomplete publication, active ownership, lease acquisition during copying, interrupted copy/publication retries, corrupt data, cancellation, root separation and verified-handle reading. They use temporary files and no broker/database/provider.

Commands:

```text
dotnet test TomasAI.IFM.Application.MarketData.UnitTests/TomasAI.IFM.Application.MarketData.UnitTests.csproj --no-restore --filter "FullyQualifiedName~RawFuturesArchiveRetentionTests" --verbosity quiet
dotnet test TomasAI.IFM.Application.MarketData.UnitTests/TomasAI.IFM.Application.MarketData.UnitTests.csproj --no-build --no-restore --filter "FullyQualifiedName~RawFuturesSnapshotRetentionTests" --verbosity quiet
```

The second command used an explicitly isolated loopback NATS endpoint through `IFM_MARKETDATA_TEST_NATS_URL`, not Development port 4222. The temporary container `ifm-sf03-nats-a0d1eb309143497f9227581dd22b6161` had no production volume, used existing image `nats:2.12.0-alpine`, and was stopped/removed after the two tests. Existing snapshot tests now clean their explicitly isolated archive directory as well as their spool.

## Remaining scope

SF01 inventory and SF03 retention are complete for this task. SF04 monthly/ad hoc acquisition, SF05 normal file-store binding and SF06 cutover/retirement remain. Normal main Development source/packages are not promoted by this qualification. Scylla continues to retain its existing data and current source writes are not disabled here. No full strategy or financial lifecycle run was performed. Ad hoc research keeps explicit files/manifests without API or database startup. DR1/SB1/V33/V8/R24 and research baselines remain preserved; Development stays stopped and IN04 deferred.
