# Replay source review, 7 December 2026

This register strengthens P5 regression checks for shared infrastructure and the new Backtesting projects. It does **not** certify every Domain business path, complete P0–P9, or establish genuine historical strategy opening/closing.

## Shared clock boundary

`shared-replay-clock-allowlist.json` contains exact file/statement/expression SHA-256 keys and occurrence counts: 395 occurrences, 337 unique reviews. New or changed sites, duplicate counts, removed reviewed sites, or a computed `Origin` getter sampling a clock/identity fail the guard. Immutable stored-origin forwarding is reviewed separately.

The scope includes `Shared*`, `Framework*`, CommandPipeline, EventProjector, EventServices, EventSourcing, Serialization, all non-test `Application.Backtesting*` projects, `scripts/Backtesting`, and `tools/BacktestingControlPipeProbe`. Build outputs, vendor code and tests are excluded. Domain projects and other application/Core composition paths require their own runtime/source evidence; this is not the earlier whole-repository clock inventory's full qualification.

Retained physical roles distinguish process/watchdog deadlines, monotonic measurements, projector claim leases, transport/capture audit, diagnostics, opaque IDs and operational backup services. A live `TimeProvider.System` fallback is documented as a composition requirement: replay must inject the scoped replay clock. Its presence in this list does not prove every constructor call does so.

Two explicit coverage exclusions remain visible: the legacy options default constructor samples the current year, and Development offline synthetic fill simulation uses physical elapsed delays. Neither is approved for recorded ES/Daily business processing. Database backup operations and synthetic live ticker generation are also outside that business scope.

The scanner is a conservative source pattern guard, not a C# semantic analyzer. Literal examples remain visible; comments are removed with line positions retained. Aliases, arbitrary wrapper calls, native code and indirect DI bindings require separate review. Domain clock reads are not silently approved by this partial register.

## Market API capabilities

`market-data-contract-reflection.json` freezes the reviewed 77-member reflected surface. `market-data-capability-review.json` records each **exact signature**, implementation source SHA-256, reachability and source-only qualification. `market-data-capabilities.csv` is the generated review view.

ES contract/native mirror/feed methods and prepared seed/session/subscription/composition/recovery operations are implemented with their ordinary source/lifecycle/value-date fences. Optional missing owner dependencies remain typed NoCoverage. The string-based futures streaming overload is implemented; the `SubscriptionAcquireRequest` overload is explicitly inherited NoCoverage. Options, acquisition, Treasury/calendar API methods and other unsupported members retain typed NoCoverage instead of live fallbacks. Calendar archive preparation through another owning path is not claimed as implementation of these unsupported API members.

All rows deliberately say `SourceReviewed_NotBehaviorallyCertified`. Source overrides are not evidence that a full historical trade completed. A changed owner file or a new/removed overload requires another review. The current public three-family round-trip qualification remains separate and incomplete until actual retained run evidence proves it.

## Repeatable checks

From the checkout:

```powershell
python scripts/Backtesting/Verify-SharedReplayClockSources.py
python -m unittest discover -s scripts/Backtesting/tests -p "test_shared_replay_clock_guard.py"
python -m unittest discover -s scripts/Backtesting/tests -p "test_market_capability_classifier.py"
python scripts/Backtesting/Classify-MarketDataCapabilities.py --contract Documents/system/backtesting-inventories/2026-12-07/market-data-contract-reflection.json --output Documents/system/backtesting-inventories/2026-12-07/market-data-capabilities.csv
```

`ReplaySourceGuardTests` in the existing Backtesting unit project invokes the checked-in guard and its negative parser/classifier tests. It requires Python on PATH or an explicit `IFM_BACKTESTING_PYTHON` executable; missing tooling fails rather than silently skipping. No production service, provider, database mutation or order is started.

Qualification: nine Python clock/parser tests and four exact-signature/source-drift classifier tests passed. The separate .NET hook result is retained in `E:/IFM/Backtesting/qualification/20261206/replay-source-guard-hooks-v1.trx`. Financial chart composed history qualification is separate: 13 reader/publisher tests, including 1,200 journal rows over two dates, retained at `financial-chart-composed-tests-v1.trx`.
