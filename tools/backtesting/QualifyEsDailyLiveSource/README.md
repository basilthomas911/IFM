# Isolated IN04 source qualification

This executable composes the explicit nonfinancial source role in a separate Generic Host. It has no listening port, database, NATS connection, broker/emulator instance, financial native intake, grant, account mutation or Development startup. Application role configuration is authored in memory; it never loads the normal API server's effective configuration.

The input is an already-prepared, pinned genuine historical source payload. Original trades and completed-cohort values enter the actual fact-only source intake. ITI publications are independently derived with the existing capture-only native calculator and enter the normal completion adapter as **CaseFeed**. Milestones enter the normal price adapter. The same serialized typed workflow evaluates both. Missing source-prefix/indicator facts remain explicit. This is a historical source/binding host proof, **not a genuine live connection or in-window live qualification**.

Build against current candidate sources, or use `-p:QualificationPackage=ABSOLUTE_PACKAGE` to consume an independently frozen current package. Pass one request file with `PayloadPath`, `PayloadSha256`, `OutputDirectory`, `MaximumRows` (1–65,536), `DeadlineMilliseconds` (at most120,000), `ItiClock` (`Bull`/`Bear`) and `FinancialExecutionEnabled:false`. Cold input decoding/pinning and configuration installation are reported separately from source execution. No wire materializer, canonical snapshot hash or JSON encoding is called during source processing. Compact outcome evidence is encoded only after normal host stop/join.

Live qualification must separately observe the genuine feed, actual current contract and producer clocks. Out-of-RTH observations cannot be relabelled as selected-strategy live execution. Full financial binding, UI deployment and crash recovery are outside this tool's scope.

## Isolated genuine live source

`QualifyEsDailyLiveSource.exe --live-source request.json` consumes an externally pinned current-session MessagePack preparation. See [current-session preparation](README.LivePreparation.md) for the implemented cold API and its actual read-only owner dependencies. Preparation is explicit and separate from the live observation; no historical fixture is promoted to current data.

The request contains `PreparationRequestPath` (the binary manifest path), `PreparationRequestSha256`, a fresh absolute `OutputDirectory`, `ObserveMilliseconds` (1,000–45,000; default 45,000) and `DeadlineMilliseconds` (at most 120,000, including the configured startup/retirement reserve). There is no financial execution switch: this role is always nonfinancial. Cold loading and native warmup are reported separately from the live source interval.

Before subscribing, the tool checks physical ET time, the normal trading calendar, the captured session/flatten bounds and sufficient remaining cohort lifetime. It must run within RTH and finish before the next required five-minute cohort. It uses actual SDK quotes/trades, authenticates the exact unique exchange-event identity at the cold-prefix tail, preserves both receiver observations separately, and verifies the replay-complete marker, suppresses bootstrap/catch-up workflow dispatch, and then publishes physically current ITIs from the normal native detector. ITIs and native price milestones use one serialized typed route and same-row coalescing.

The producer is explicitly `IsolatedLiveNative.NormalDetector.DirectPublication`; it does not claim a durable actor/projector receipt or an identical previous production checkpoint. Derived cold indicator receipts retain their bootstrap-model provenance. No source replay is executable strategy replay. Quiet/None-only intervals are inconclusive, and source, routing or unexpected semantic errors are retained. The disabled financial authority boundary never becomes approval or No Trade. Encoding diagnostic output occurs only after stop/join, outside the strategy hot path.

Offline tests and a successful build establish implementation evidence only. Actual current preparation and a genuine RTH run are still required to close IN04.

