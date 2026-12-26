# SP09a enforcing-owner inventory — source assessment

Status: inventory completed; exact SDK focused component qualification passed 25 scenarios (see SP09a-Sdk-Qualification.md); **SupervisionReady is not yet qualified**. This document starts no host, Development process, lifecycle or infrastructure. DR1 and SB1 remain frozen. Existing component evidence is retained with its original scope; source reachability does not substitute for execution evidence on newly consumed packages.

## Profile and enforcement

The concrete inherited component profile is `tools/backtesting/NatsBufferGrowthProbe/resources.json`, profile `sdk-geometric-allocation-component`, SHA-256 `ca781be7c5950adbf4a1eba271cbb51d5047d2902f13c24dd633abbd80f74b68`. Its values are finite and source-validated. It is a component profile, not authorization for a future application profile.

| Budget/scope | Finite inherited values | Concrete enforcing owner and breach behavior |
|---|---|---|
| Original physical attempt / reserve | 1,800 s / 60 s | `CaseSupervision.AttemptSupervisor`; original monotonic anchor, closes admission/cancels on expiry; no phase resets of total |
| Preparation / phase / I/O / no-progress | 600 / 300 / 120 / 180 s | `AttemptSupervisor`, `SupervisorEffectObserver`, tracked physical operations and progress; cancellation and explicit supervision failure |
| Cleanup / physical join | 30 / 15 s | supervisor cleanup token, worker owned cleanup and tracked operation join; unjoined work remains visible |
| Queue / in-flight | 10,000 items / 6,291,456 bytes / 64 | `BoundedWorkQueue`, credits retained through physical lease completion; `SupervisorNatsBufferBudget` also admits before SDK serialization and bounds pending admissions |
| Raw SDK buffers / overrides | same 6,291,456-byte profile budget | fork `NatsBufferOwnership` plus MessagingInfraV3 `SupervisorNatsBufferBudget`; reserve capacity before growth, refuse incompatible pools/overrides, retain escaped-copy credits to physical lifetime; new owners forbidden during cleanup |
| Process memory | 4,294,967,296 bytes | `ResourceWatchdog` samples every 1 s; controller `AuthenticatedOwnedProcessScope` authenticates PID/start/image/hash and combines worker/native/backend processes; observation failure closes admission |
| Disk / original / temporary / free reserve | 10 / 5 / 2 / 1 GiB | `ResourceWatchdog` preflight and retained monitors, bounded 100,000 entries/depth64/min(I/O,5 s) scan; reparse paths rejected; unavailable observation fails explicitly |
| Database connections | aggregate64, chart reserve2 | `W10ConnectionPoolPolicy` validates final resolved DSNs, limits variants and per-DSN caps; `CaseOwnedResourceBackend` creates role CONNECTION LIMIT and authenticates receipt. Server readback is required; client caps alone are insufficient |
| Observer/UI | one chart read / ≥1,000 ms; 500 rows/page; 4 MiB response; 10,000 console lines | `ObserverReadGate`, bounded JSON/chart adapters; skip concurrent polls and reject response/display overflow |
| Chart plots | 3 charts,12 series,5,000 points/series,60,000 total;2 MiB plots,256 KiB metadata | profile validation and `ObserverReadGate.RequirePlots`; projection remains readonly |
| Causal receipts | startup100,000 / default10,000 | profile parser requires explicit positive values; ordering adapters must bind these exact selected values |
| Ownership / cancellation / fencing | exact run,generation,operation,original request/profile/package pins | WorkerProtocol.V2, `CaseAccessComposition`, backend authority, owned stop/join; stale identity refused, financial recovery remains separately owned |

The current combined process scope is present in `tools/backtesting/CaseControl.Host/OwnedResourceHostComposition.ProcessScope.cs`; older evidence describing only separate sampled scopes must not be repeated as the current implementation. Sampling is a detection bound, not an OS hard memory quota. Application decoded DTOs/original inputs/outbox copies are separately memory-owned; SDK byte accounting is not a claim of total CLR heap accounting.

## SDK disposition and exact inherited package identities

Pinned NATS upstream: `8405853a0b30c16d487755d47d12782ea5379dd8` (3.0.1). Selector: `TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/SupervisedSdkRuntime.references.props`. It selects fork Core/JetStream, MessagingInfraV3, CoreInfraV3, StorageInfraV2 and ApplicationStorageInfraV2 projects. `ReplayApplicationHost.RunAsync` installs `SupervisorNatsBufferBudget` before configuration/Core DI. The inherited normal application path therefore **reaches** NATS; no `NotUsedByProfile` waiver is justified. Future supplied-snapshot profile transport reachability must be independently established.

| Assembly | Exact SB1-selected SHA-256 | Disposition |
|---|---|---|
| NATS.Client.Core.dll | `6cd7ed1bc2db744cc69bc5ec8485cb7e150783656c939c92b1d8f767caaa2457` | NeedsRequalification for newly consumed SP09 packages |
| NATS.Client.JetStream.dll | `9054ae766badda26b7e609a053933389322fad325566cbb9a266f76c79e467b2` | NeedsRequalification for newly consumed SP09 packages |
| TomasAI.IFM.Framework.Messaging.Nats.dll | `e46d2b4205a25c29afbfef2d4b5bb415dc8dd51ae33c36a926e8d349af8c62af` | NeedsRequalification for newly consumed SP09 packages |
| TomasAI.IFM.Application.Api.Server.Core.dll | `1e5a5a8382b01fa3bf905e9e17cffd5bd7506db976d9fb048e05e7f7b8e37f97` | NeedsRequalification for newly consumed SP09 packages |
| TomasAI.IFM.Framework.Storage.dll | `91bcab0f72338e0969adb7e5131826c5c09733d7a1b4593e1d8b49f0792e9124` | NeedsRequalification for newly consumed SP09 packages |
| TomasAI.IFM.Application.Storage.dll | `77a48f42838754aa7d5456ae1868213df3a3d52ddcb1cc01a9110aa060c82efe` | NeedsRequalification for newly consumed SP09 packages |

These are SB1 materialization identities from `Documents/system/backtesting-inventories/2026-12-18/sb1-materialization/selected-owner-copy-audit.json`, not claims that current candidate outputs are byte-identical. That evidence records matching owner copies; it does not establish SP09 runtime readiness. Retain original W10a qualified binaries/receipts: their hashes differ from rebuilt SB1 SDK outputs. Never silently replace the selected fork with NuGet SDK packages.

Original detailed evidence remains in the isolated `ifm-dr1-blockers/ifm` checkout: `Documents/system/backtesting-inventories/2026-12-18/w10a/W10a-Sdk-Buffer-Ownership-Qualification.md`, `W10a-Supervision-Enforcing-Owner-Inventory.md`, and `.artifacts/w10a/evidence/nats-sdk-final-{network-receipts,independent-joins}-v1.json`. Historical bounded transport/allocation/override tests are reusable evidence of the exercised source design, subject to exact source/package delta review. They do not qualify changed consumer binaries automatically. Fork README's old pending verdict must not override later immutable receipts, nor should those receipts be widened to a new application profile.

The new source-compatible SDK component package closure has now passed exact-pin requalification under `UseSnapshotContracts=true`; see `SP09a-Sdk-Qualification.md`. This updates only that component disposition to ReusableWithEvidence. The SB1 identities above remain historical and are not silently replaced in frozen SB1 or any future runtime profile.

## Additional focused qualification completed

The current `CaseSupervision.UnitTests` owner passed 23 checks: original total/retry/reserve, no-progress witness, uncooperative I/O tracking/join, in-flight byte retention, pool/observer slots/cadence/display bounds, process memory detection and bounded/retried disk observations. The exact historical W02 resource input was copied read-only into the candidate and its source/target hash retained; frozen evidence was not changed.

A new `SP09aProcessScope.UnitTests` package passed 20 aggregate ownership/memory checks from the existing ProcessScopeTests against the exact existing AuthenticatedOwnedProcessScope source. Its compile symbol excludes only the full Host composition tail; it does not create a replacement owner or fake protocol. WorkerProgressGate and StrictControlJson were moved unchanged into separate source files within their original namespace/normal assembly, enabling the component fixture to link them without the unrelated frozen legacy importer. Host defaults and runtime assembly identities remain unchanged. The fixture verifies the exact test-owner and four actual source-owned protocol/control/supervision dependencies before effects; package/source pins and proof are retained. This is component source proof, not a claim that the full CaseControl.Host runtime package is qualified.

Exact receipts are in `.artifacts/sp09a/sdk-components-20261219T164913201128Z`: `sp09a-supervision-components.trx` (23), `sp09a-process-scope.trx` (20), component package manifests and source manifests. The process fixture includes owned short-lived helper processes, stopped/joined by its existing finally cleanup; no application host starts.

## Required qualification before SupervisionReady

1. Select and pin named immutable snapshot profile(s), with exact finite limits and scope. Bind supplied-snapshot-only execution without requiring native ES/VX/history bootstrap; record whether any actual path instantiates NATS. Current inherited RunHostV2 remains a full normal-application path, so this new profile binding is SP09b work.
2. Root builds the component-only package closure, records every consumed hash and selector/source revision, and compares changed owners against historical receipts. Preserve SB1/DR1; no wildcard unverified runtime substitution.
3. Re-run only invalidated bounded supervision/SDK fixtures with owned output manifests: allocation-before-send/growth, Core/JetStream channels/replies/custom overrides, saturation and cancellation; exact pins, peak counters, independent join and absence of retained owned processes/ports. No full application bootstrap or Development load is needed.
4. Exercise aggregate process observation with authenticated worker/native/backend identities, PID reuse/change, missing required process and scan/observation timeout; establish sampling/detection scope truthfully.
5. Prove selected finite database server role connection cap and final DSN enforcement, disk preflight/reserve/scan refusal, observer/UI bounds, original total deadline, physical I/O timeout, cancellation/fencing and unjoined cleanup using bounded owned fixtures.
6. Record each fixture's actual package/profile identity, verdict and breach code. Any required unresolved byte ownership blocks that runtime profile. Do not label a future transport-free profile NotUsedByProfile without concrete unreachable-path proof.

No integrated-startup or lifecycle readiness is asserted here. The SP08 audit sink's item/byte/physical-append limits and diagnostics are additional component owners, not substitutes for the profile's whole-process memory/disk/SDK supervision. Strategy evaluation stays best effort realtime with no strategy replay; read-model rebuild replays committed audit events only.
