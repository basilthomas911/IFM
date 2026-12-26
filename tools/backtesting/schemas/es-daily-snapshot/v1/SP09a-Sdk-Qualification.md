# SP09a pinned SDK focused qualification

All 25 focused scenarios passed: 14 no-network memory/constructor cases, 4 actual allocation/growth cases, and 7 private native NATS network cases. This qualifies the exact component packages and exercised paths, not a whole application profile or SupervisionReady.

Evidence: `.artifacts/sp09a/sdk-components-20261219T164913201128Z/sdk-qualification.json`; complete fresh package/resource/source manifests, individual receipts, outcomes, build logs and independent native joins are retained alongside it. No Development process, application host or financial lifecycle started. The seven owned native server identities joined gracefully; independent PID/start-time checks found none still running and loopback port 14222 had no listener afterward.

Pinned NATS upstream is `8405853a0b30c16d487755d47d12782ea5379dd8` (3.0.1). Exact exercised owner hashes:

| Owner | SHA-256 |
|---|---|
| NATS.Client.Core | `9b9c544e06a6f9e2f90b46273b2b7d0545e4ed57b96e7d2a7790907e65e29f27` |
| NATS.Client.JetStream | `dbf00f49547430d954762145caed0354d454544365fdc60ebc8a8047ccf2a78c` |
| TomasAI.IFM.Framework.Messaging.Nats | `f4ccb05a2717fb3e39ca302eef13f1ebe598c0571f8ee9860d0809e68c02951d` |
| TomasAI.IFM.Application.Backtesting.CaseSupervision | `e2d0ca9df755ce87245924315065521e02b055c997b106f4b61eb6c9620e1cee` |

The build uses explicit `UseSnapshotContracts=true`: CaseAccess references actual Shared.Contracts; MessagingInfraV3 references actual Shared.Contracts/Framework.Serialization plus declared NATS.Net 3.0.1/Newtonsoft 13.0.4 packages, with the selected fork Core/JetStream project owners. Legacy default references are retained. This resolves missing monolithic legacy Shared.dll package imports without copying frozen binaries. The native network fixture links the actual unchanged OwnedHiddenNatsConsole source under its opt-in compilation symbol, with exact native/helper/fixture file hashes recorded before effects. It does not instantiate CaseResources/application hosts.

Coverage includes null-owner compatibility; actual raw array preallocation refusal; escaped alias retention after queue removal/GC; geometric growth; self-held growth refusal; allocation cancellation; custom array-pool rejection; Core/JetStream per-call capacity/drop rejection; physical hard deadline without timer ticks; sealed admission and established cleanup; bounded finalizer faults; Core publish/subscribe; JetStream acknowledgments; direct replies; reconnect; pressure; independent observation that oversize publication did not reach broker; and 100,000 escaped deliveries plus 100,000 replies with pressure collection. Network receipts contain exact checks and scoped timing/counters; rough throughput cases are not production benchmarks.

Disposition is **ReusableWithEvidence** only for these exact component packages and exercised paths. Old W10a receipts remain immutable. The inherited SB1 hashes are separately listed in the enforcing-owner inventory. A future runtime binding must explicitly select and verify these owners, preserve the opt-in source-reference choice, install ownership before every reachable transport allocation, and qualify any changed package/call path. No NotUsedByProfile waiver is justified for the existing normal RunHostV2 NATS path. Whole-process sampled memory, disk, DB cap, observer, ownership and stop/join profile gates remain separate SP09a work.
