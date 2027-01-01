# SF06 bounded source promotion and Development handoff

Revision: 0.1. Promotion has been executed and qualified; see [SF06 evidence](ScyllaDB-File-Replacement-SF06-Qualification-v0.1.md). The recipe below records the reviewed procedure. Development remains stopped, IN04 deferred and all existing data preserved.

## Exact source set

[The closed allowlist](../../scripts/Storage/SF06-Source-Promotion-Allowlist.json) selects SF01-SF06 source, tests, deployment configuration and documentation only. It deliberately excludes `.artifacts`, build outputs, research inputs, databases, raw archives, broker ledgers and unrelated StoneX documentation. No file deletion or branch merge is part of promotion.

At inventory, main is `1a07da0e1a35737d2529f7c5eaebf506ecf75c06` and candidate is `a06ba903e9fa112b3410c83a6991937300d7e03b`. Their histories diverge by four main-only and five candidate-only commits. The broad branch diff contains 236 paths and large archived-evidence deletions; it must not be applied wholesale. The tracked runtime files in the SF allowlist start from identical committed blobs in both branches, allowing the reviewed candidate edits to be promoted without replacing main's newer unrelated commits.

Run the [read-only preflight](../../scripts/Storage/Prepare-EsFileStorePromotion.py) after every participating owner has finished:

```powershell
python scripts/Storage/Prepare-EsFileStorePromotion.py `
  --source C:\repos\ifm-integration-v24 --target C:\repos\IFM `
  --allowlist scripts/Storage/SF06-Source-Promotion-Allowlist.json `
  --output D:\IFM\Backtesting\ScyllaFileReplacement\SF06-Qualification\source-promotion-preconditions-final.json
```

The tool records each candidate/target SHA-256 and length, both committed baseline blobs, and a replacement disposition. It rejects changed HEADs, differing tracked bases, unexpected main edits, conflicting untracked source, missing selected files and unsafe paths. An existing untracked Scylla plan/document must be preserved before replacement. It writes only its new evidence file and never copies source, changes git or controls services. The initial preflight passed source compatibility with zero conflicts, while correctly reporting that no file-default configuration was selected yet.

## Preconditions before any copy/default switch

1. Current required ES coverage, actual instrument/expiry mapping, restored-root reads and the source/batch ownership model must be qualified. An old successful historical fixture is not a current-session default. Missing intervals require explicit existing-source preparation; this task permits no paid download.
2. Development processes must still be stopped. Verify using the existing `Get-IFMDevelopmentProcess.ps1` and independent process inventory; do not launch the manager as a precondition check.
3. Final allowlist/preflight must include the finished observed-cache and retention work and match the exact candidate bytes being copied. Preserve every existing target file in a new rollback directory outside both repositories, recording its original relative path, bytes and SHA-256. Do not overwrite prior rollback evidence.
4. Copy only the allowlisted files whose target still matches the preflight; verify each copied file matches its selected candidate bytes. Preserve newer main commits and every nonselected path. Do not run `git clean`, reset, bulk checkout, directory replacement or branch-wide merge.
5. Set source ES defaults only to the actual qualified configuration, then validate the resulting isolated composition/package. A recorded source-only preflight does not itself approve coverage, restore or service retirement.

## Source-selected configuration across preserved roots

The VS Code package recipe uses `Prepare-NativeAcceptance.ps1`, while the ordinary `Start-IFMDevelopment.ps1` previously launched its source Manager directly. The Development owner registry can retain an older API content root to preserve ledgers and other mutable owners. Changing only source `appsettings.Development.json` would therefore be insufficient.

The SF06 handoff pins the source-selected `Storage:RawStore`, absolute `Storage:FileArchive:ConfigurationPath`, and qualified `Storage:FileArchive:NativeLibraryPath` onto both API and native Market Data child environment/command-line settings, just as it already pins the trading workload. The ordinary Start script now conditionally prepares this handoff when FileArchive is selected and runs the resulting owned `FileArchiveManager`. It does not copy settings over a preserved financial content root or alter its owner registry. `Start-IFMDevelopment.ps1 -NoBuild -PrepareOnly` validates/prepares existing packages without launching applications or the optional backup cutover worker; it refuses to stop running Development applications.

The shared composition loads the selected configuration document once. That document explicitly declares `TradingWorkload:Profile=EsOnly.v1`, `Storage:RawStore=FileArchive` and the qualified `Storage:FileArchive` options. Relative raw/definition file paths remain under its configured absolute archive root. Native library selection is pinned to the package being prepared. `MinimumFreeBytes` is read from the selected document and forwarded to the durable batch destination; normal policy selects a 5 GiB floor. This is ordinary cold configuration loading, not market-event serialization or per-Run preparation.

## Compatible build/package recipe

Root owns the serialized build queue. First build the promoted API Core/API and native managed host using the existing .NET version; run only focused changed-path checks and reuse SF01-SF05 evidence. Acquire no data and do not start business/financial hosts.

For a full normal Development package, use the existing `Build-NativeHost.ps1 -Configuration Debug -OutputDirectory <new-qualified-package>` and ordinary VS Code API/eGui/Manager/Scheduler build tasks. Preserve the prior package rather than replacing a running or frozen package. The native build script uses its project's E: target junction and verifies the copied DLL/PDB against the selected profile. Setting an unrelated `CARGO_TARGET_DIR` while packaging from `implementation/target/development` would select inconsistent files; do not combine those recipes.

Verify package DLL/PDB hashes, source/config identities and preserved financial/raw owner paths before preparing a new stopped manager handoff. Frozen DR1/SB1/V33/V8/R24 packages are neither build targets nor rollback workspaces. A successful package build does not authorize Development activation or IN04.

The final controlled Scylla restart-policy/stop and rollback sequence is specified separately in the [retirement runbook](ScyllaDB-File-Replacement-SF06-Retirement-Runbook-v0.1.md). No volume deletion is permitted.
