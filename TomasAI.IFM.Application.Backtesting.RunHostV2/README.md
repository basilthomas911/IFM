# W13 normal worker epoch overlay

This is a candidate harness overlay, not an unchanged DR1 package. It compiles the ordinary Backtesting/RunHost harness sources against existing frozen normal binaries. It neither modifies nor rebuilds strategy, domain, Core, UI, or the five prepared-history implementation assemblies.

- `TomasAI.IFM.Application.Backtesting.EpochOverlay`: preserves the normal Backtesting assembly identity, links unchanged source, and copies the coordinator/dispatcher to add epoch admission guards and exact quiescent input/native watermarks. V2 EOF retains the last admitted time; v1 behavior without the installed protocol is retained.
- `TomasAI.IFM.Application.Backtesting.RunHostV2`: links unchanged normal host code and copies only its entry, invocation guard, channel, host, and run. It uses the genuine normal startup/capital/market/coordinator/reconciliation composition. The existing cache import port is selected after ordinary registration, using the verified portable path adapter and normal SimpleInjector cross-wiring.
- `WorkerProtocol.V2`: reads the existing durable controller read-only, authenticates exact process/attempt/epoch and immutable pinned input bytes, permanently seals admission, and records final cuts/financial originals. It never acquires the controller lease or writes controller state.

Entry: `dotnet TomasAI.IFM.Application.Backtesting.RunHostV2.dll --backtesting-worker-v2 <owned v2 invocation>`.

Normal mode requires a genuinely prepared normal invocation/target/generation owner marker, explicit runtime root, pinned static configuration pair outside mutable grants, and portable history bindings. Configuration and all launch inputs retain read-only hash-verified leases for worker lifetime. There is no ambient profile/resource fallback. The normal payload's legacy fingerprint remains distinct from the portable submitted request fingerprint.

`ProtocolQualificationOnly` runs the same executable and genuine administrative kernel without constructing normal DI, starting services, decoding/replaying native input, or trading. Its receipts always report normal application started/joined false. Such evidence cannot qualify normal startup or lifecycle acceptance.

Financial-at-cut is the immutable original normal financial report plus committed emulator checkpoint. Completion also requires normal subscriptions/projections, no undisposed exposure, and no pending broker operations. Failure prefixes preserve the available originals with incomplete flags. Stop never fabricates cancellation, closes a trade, or bypasses reconciliation. A pending physical read-only capture prevents a false normal-joined claim.

Runtime output is private under `.artifacts/w13/overlay/TomasAI.IFM.Application.Backtesting.RunHostV2/net11.0`. The backend package must also pin static configuration and the immutable source-selected native executables/libraries/data, and include required platform runtime assets from the frozen runtime package. W04 must genuinely prepare fresh owned resources. Actual normal startup/bootstrap qualification remains W06; no full lifecycle or development startup was performed for this overlay.
