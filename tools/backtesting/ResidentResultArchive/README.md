# Resident external recovery archive

`Capture.ps1` reads one terminal run through existing GET APIs and a repeatable-read READ ONLY transaction. It writes only a fresh caller-selected archive directory. It never saves/discards/resets/replays a resident run. Use C: for scratch/output.

Supply `-ProfilePath`, `-RunId`, `-Generation`, `-EvidenceDirectory`, and `-OutputDirectory`. Private profiles/credentials are read to access the existing service and database; none are archived or logged. File names and SQL tables are explicitly allowlisted. The source-owned run database supplies all 64/320-style strategy snapshot/decision records, group evidence, projection checkpoints, original audit payload bytes and committed event-log bytes. The archive also contains current financial/source evidence and existing independently captured case evidence.

Independent verification:

```powershell
python verify.py --verify C:\archive\archive.zip --manifest D:\IFM\Backtesting\ResidentSharedUI-v2\eight-case-manifest.json --case 07-AfternoonBearExtension-Profit
dotnet C:\IFMBuild\ResidentSharedUI-v2\archive-decode\bin\Decoder.dll C:\archive\archive.zip C:\archive-normal-event-proof.json
python -m unittest -v test_verify.py
```

The first command verifies entry lengths/hashes, canonical/source-payload hashes, all five operator slots for every snapshot, all four strategies per group, full projected/source JSON equality including finalization, closed stream/revision coverage, stable run/generation/sourceEpoch, released financial ownership, actual ledger isolation/cash/flat state, joined runtime boundary, source/chart row coverage, and optional manifest counts/hash/strategy/date/cash oracles. The second uses the existing frozen normal EventLogMessagePackCodec to decode every committed event and match its ID, type, stream, schema, exact payload bytes and hash against the projection. Both are required for a release decision.

This is `IFM.ResidentSourceOwnedRecoveryArchive.v1`, an external preservation artifact. It is not a byte-identical ordinary result export and does not change the original session's SaveState. Runtime reference graphs, unexposed per-batch handoff fields, and exact frozen pre-save metadata cannot be reconstructed through existing APIs; no values are invented. Exact durable strategy/source decisions, financial receipts, actual ledger and exposed handoff evidence remain preserved. Parent orchestration separately decides whether to release only RAM through the normal explicit action after independent verification. The tool does not make that decision or perform it.
