# Isolated current-session preparation

This is an explicit **cold API**, separate from live source observation. It does not start Development, the preparation owner's background loop, a broker, emulator, financial owner, NATS server or API listener. No strategy is dispatched while preparing the factual source prefix. No actual capture or live observation is established by a successful build or unit test.

## Calling the real cold preparation API

The caller supplies the actual normal **read-only** query services and configuration for the intended published ES/Daily assignment:

```csharp
LivePreparationCaptureReceipt receipt = await LiveSessionPreparationCapture.CaptureAsync(
    readOnlyServices, configuration, actualCalendar, TimeProvider.System,
    freshAbsoluteOutputDirectory, cancellationToken);
```

This is the C# API. The V2 executable's `--prepare-live` control path wraps it with the explicit pinned profile and observation limits; use that request contract rather than inventing extra switches. `readOnlyServices` must contain genuine working implementations of:

- `IMarketDataQueryApi`: current and exact futures definitions, and the normal calendar sources required by the configured market policy.
- `IParameterSetsApi`: the actual assigned published bundle and its child parameter records.
- `EsDailyConfiguredAccountScope`: configuration identity only, with the intended account alias. It does not grant financial execution.
- `EsDailySourceReadStore`: normal committed history needed by the guard/H2 preparation.
- The normal workflow configuration resolver's read dependencies and, when applicable, market event-risk calendar adapter/cache and canonical limits.

The supplied configuration uses the normal assignment scope (`TradeBroker:Emulator:AccountAlias`, configured FundId and PortfolioId), plus any genuine normal cold resolver settings. Do not print credentials or replace missing owner answers with fixture data. Do not register the complete `AddEsDailySnapshotPreparation` extension, because it also introduces financial services. The source-only composition guard rejects registered financial owners.

The method queries the actual current ES definition, invokes `EsDailySnapshotPreparationOwner.RefreshAsync` once without starting it as a hosted service, and obtains the normal independent preparation publications. It requires real current metadata including dataset, raw symbol, publisher, instrument and original definition reference. It never hardcodes a delivery contract or rewrites a historical assignment.

## Concrete factual bootstrap

An optional registered `ILiveCurrentFactsCapture` may export an existing genuine normal owner. If none is registered, the implementation uses `NativeReplayLiveCurrentFactsCapture` and the concrete `LivePreparationReplaySource` SDK adapter. It requests up to 23 hours of actual trade-source replay through the existing licensed native live feed, with a 120-second bound. It does not invoke the paid Historical API or generate strategy replay.

The replay feeds the existing `FuturesTradeSessionBarAccumulator`, `FuturesEmaAccumulator` and `FuturesAtrWilderAccumulator`/signal factory. Only completed five-minute bars enter EMA20/50/200 and Wilder ATR14. Insufficient coverage or warmup remains an explicit preparation failure.

Historical bootstrap calculations use the explicit model `IN04.DerivedHistoricalBootstrap.EventTime.NormalKernels.v1`. These are new isolated derived publications, **not original durable actor events or proof of the exact previous production checkpoint**. Their calculation-version identity is retained in the EMA/ATR receipts. The cold capture's source label identifies both normal read owners and the isolated SDK-derived bootstrap.

The isolated native owner starts at its first causal warm current-session observation and must start before 09:30 ET. Its new owner epoch is distinct from the original SDK replay epoch, which is separately retained. The prefix preserves exact original wire sequence, event/receive nanoseconds, decimal price and size. It does not assert an unobserved complete Globex history. The later live driver must authenticate the exact unique exchange-event identity at the prefix tail against actual replay before admitting fresh live RTH events. It preserves both capture-receive observations separately; see the versioned boundary contract below.

## Binary outputs and bounded reuse

The fresh output directory contains pinned MessagePack artifacts: the actual current reference, four normal configured templates, independent auxiliary data, compact raw prefix chunks, shared causal cohorts, actual/explicitly derived EMA/ATR publications, frozen latest inputs and bootstrap provenance. The manifest is externally SHA256-pinned. Hashing, decoding and owner reads occur only during preparation/load, never per live signal.

`LivePreparedSession.Load(manifestPath, clock, manifestSha256)` verifies scope, value date, current reference, original coordinates and causality, exact matching completed EMA/ATR cohort and receipt identities. A file pin does not authenticate a future network boundary; `LiveBoundaryAuthenticated` remains false in preparation.

The first bounded implementation uses a frozen genuinely current completed cohort. `RequireObservationWindow` requires the whole observation to finish before the next five-minute completion is required and before manifest expiry. An early-morning capture cannot be reused as fresh 09:30 indicator evidence. Refresh actual preparation near the intended proof window; do not refresh timestamps on stale values. A resident continuous indicator publisher is not claimed by this bounded tool.

## Current status and qualification limits

Code availability is separate from genuine current data availability. This implementation turn starts no live feed and captures no December 31 owner data. The known preserved reference is a normal December 18 current-contract capture; it is not a current-session prefix/cohort. Read-only API/database availability has not been established merely by finding that file. Missing actual owner answers, bootstrap coverage or fresh cohorts leave the RTH request not ready.

Unit tests exercise offline data labeled as unit-only fixtures, including normal-kernel warmup and factual intake. They cannot establish a genuine RTH source proof or financial admission. Development and financial execution remain disabled, and DR1/SB1/V33/V8/R24 remain preserved. The eventual live proof must retain any exact financial-authority boundary instead of calling it approval or No Trade.

## V2 direct read-only source composition

`LiveReadOnlyPreparationSources.Create(configuration, clock, calendar)` supplies actual normal query capabilities without a NATS query host. Set `IN04:PostgresConnectionStringEnvironmentVariable` to the **name** of an existing environment variable containing the intended PostgreSQL DSN. The DSN is not logged. The overload also accepts actual named `IDbConnectionSettings`. `IN04:QueryTimeoutSeconds` is bounded to 1–120 (default 30); `IN04:MaximumSourceClockLeadMilliseconds` defaults to the normal non-Development value 0.

Only Configuration, Securities, EventSource, Reference and MarketData contexts are admitted. Every connection is cloned into a separate `IFM.IN04.ColdReadOnly.v2` pool with `default_transaction_read_only=on`. No server-wide or role settings, schema initialization or migrations are applied. Existing ambiguous session options are rejected. A context path that requires a write must fail; never disable read-only protection to make it succeed. ID allocation is denied.

Before any owning read or SDK preparation, `VerifyReadOnlySessionsAsync` opens all five actual sessions through the normal credential/pool resolver and requires both `default_transaction_read_only` and `transaction_read_only` to be `on`. Its receipt contains only setting names and statuses. Public capture/inspection APIs enforce this guard themselves; the CLI saves the proof and uses internal verified paths to avoid repeating those same status queries.

The local adapters allow only actual normal current/exact futures processors, the assigned ES bundle processor and download-history processor. Other interface methods throw before transport. Normal catalog capability/reference validation and calendar coverage reads remain enabled. No business query algorithm is copied, and no broad set of fake API methods is authored. `InspectAsync` can perform these actual cold owning reads without starting the SDK feed, reporting missing configuration, history and calendar facts explicitly.

After factual SDK bootstrap, capture performs **fresh** normal owning preparation with `RefreshUntilAsync`. The normal resolver intersects cohort expiry with actual published policy retirements. Ordinary `RefreshAsync` retains its original expiry. No global TTL changes or old configuration timestamp rewrites occur. The genuine primed calendar roster and coverage receipts are exported along with the independent preparation publications; missing coverage is a preparation failure.

These adapters are implementation, not evidence that a particular database contains all required publications, history, definitions or calendar coverage. Actual cold reads must establish those facts under the intended source identity before preparation is admitted.

## Qualified split sources and explicit calendar

The cold profile may define `IN04:SourceConnections` with exactly these five entries: `ConfigurationDbConnection`, `SecuritiesDbConnection`, `EventSourceActorDbConnection`, `ReferenceDbConnection`, and `MarketDataDbConnection`. Each entry requires `Database`, may override `EnvironmentVariable` (otherwise the existing base DSN variable is used), and may require `ExpectedDatabaseOid`. Unknown or incomplete mappings fail closed. Actual PostgreSQL database name/OID and both read-only flags are checked before owning reads; resolved DSNs and credentials are not exported. With no map, the pre-existing single-source environment binding remains supported.

For the isolated December qualification, Configuration/MarketData/EventSource point to the qualified copy while Securities/Reference remain original read-only sources. This does not migrate the original schema or make the selective clone self-contained.

Actual `--inspect-live-preparation` and `--prepare-live` require `IN04:ExchangeCalendar:Path` and `Sha256`. The pinned cold JSON input carries `Version=1`, `TimeZone=America/New_York`, an `InputScope` description, a `Holidays` date array, and `EarlyCloses` entries with `Date` and `LocalClose` (`HH:mm`). The already-qualified exchange schedule supplies these facts; the tool neither invents holiday coverage nor changes product calendar defaults.

Preparation manifest version `IFM.IN04.LiveSessionPreparation.MessagePack.v2` carries this exact schedule as a pinned binary artifact. Bootstrap calculations, normal preparation, the fresh resident runtime and live RTH admission all use the supplied calendar. Loading an old manifest without the calendar is rejected; old packages and files remain intact. Calendar parsing/hashing, source identity queries and binary loading are cold-only. No calendar file/configuration access, JSON, hashing or SQL is introduced into live strategy observation.

## Boundary identity v2: distinct capture receipts

`IN04.UniqueExchangeTradeBoundary.v2` authenticates the exact unique combination of publisher, instrument, exchange event nanoseconds, venue sequence, price and size, with a usable new-trade action. It uses the documented inclusive `ts_event` replay start for Trades. It does not use a numeric timestamp tolerance.

The prepared raw prefix remains unchanged. A matched replay record retains its actual receive nanoseconds in a separate `BoundaryAttestation`, alongside `OriginalPrefixTail`, `MatchedReplayTail` and signed `ReceiveTimestampDeltaNs`. The live qualification output includes the explicit `BoundaryIdentityModel` and this attestation; structural success requires it. This is a unique exchange-identity proof with distinct capture receipts, not a claim of bit-identical raw records across connections.

The genuine v7 observation had all six exchange-identity coordinates identical and receive timestamps differing by 31 ns. The reason for this vendor receipt difference is unconfirmed. Official [Trades fields](https://databento.com/docs/schemas/trades) distinguish the capture-server receive timestamp from venue event time and venue sequence, and the [timestamp conventions](https://databento.com/docs/conventions/common-fields-enums-types) describe hardware/PTP receive timestamps without guaranteeing cross-connection byte identity. Native normalization copies the supplied receive value; this tool neither corrects it nor attributes the observed difference to a documented vendor adjustment.

If two prepared records have the same exchange key, different receive times cannot disambiguate them: preparation fails closed. Unknown keys, duplicate/out-of-order overlaps, invalid receive chronology, correction/error flags and missing replay-complete markers still reject. Physical RTH/freshness/cohort gates and the post-replay fast path are unchanged. Historical reconstruction still dispatches no strategy intent; no financial execution is enabled.

## Bounded observation duration

`LiveSourceRequest` keeps its 45-second default. An explicit quiet-market observation may request up to 70 seconds, while the total deadline remains at most 120 seconds and `ObserveMilliseconds + 50000 <= DeadlineMilliseconds` remains mandatory. Thus 70 seconds requires the full 120-second total bound. The entire observation plus its existing 30-second cohort margin must still fit the prepared RTH session and current completed indicator cohort. No signal, route, eligibility, freshness or shutdown condition is waived. Zero qualifying events remain an inconclusive observation, never a workflow qualification pass.

## Pinned historical five-minute seed for afternoon bootstrap

An afternoon cold host can no longer warm EMA200 before 09:30 from its rolling 23-hour SDK replay alone. The optional paired settings `IN04:BootstrapSeedManifestPath` and `IN04:BootstrapSeedManifestSha256` identify a preserved same-session/instrument capture as a factual historical seed. They admit only its externally pinned complete five-minute OHLC observations ending at or before the new replay start. They do not admit its expired live cohort, configuration, native strategy decisions or workflow intent.

The replay start is rounded down to a completed five-minute boundary (still within 24 hours). Prior observations must have unique identities, matching contract/value dates, correct session alignment, usable OHLC/market-time bounds and contiguous coverage through that boundary. A gap is allowed only across the supplied calendar's actual session close/open. The unchanged normal EMA and Wilder ATR kernels apply these historical bars before consuming the new genuine SDK replay. The first causal warm current-session observation must still precede 09:30. Missing seed coverage fails explicitly; no guard is waived.

The original pin is recorded in `LiveOwnerBootstrapProvenance.Scope` as `PinnedHistoricalBars/<manifest SHA>`. All newly exported indicator observations remain labeled as isolated derived historical bootstrap, not original production checkpoint restoration. Current policy/calendar preparation and the latest indicator cohort are obtained afresh; live boundary authentication remains mandatory. The seed is cold-only and adds no serialization, hashing, SQL or strategy dispatch to the live hot path.
