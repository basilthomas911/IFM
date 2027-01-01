# ES-only native Host startup qualification

This executable tests the same `NativeWorkloadScope` demand selection and `NativeWorkloadStartupPlan` activation sequence used by `NativeDatasetBackend`. The default run does not start a Host, native runtime, provider connection, PostgreSQL connection, broker connection or financial execution.

Coverage:

- A registry containing ES, both VX maturities and an ES option produces only one `FuturesGlbx` ES root; the excluded gateway callback is never requested.
- Recording callbacks for first startup, repeated startup, recovery and a replaced ES contract execute reset and ES activation without options background configuration. Existing session idempotence remains owned by `NativeSessionStartRequests`.
- Full/DailyFutures native source selection retains the prior VX/options behavior; ES-only is an additional profile.
- Mixed direct feed demands, VX/options recovery, option identities, broad definitions, empty history and VX historical requests fail before provider operations.
- Caller mutation after admission cannot change the frozen startup plan.
- Disabled status is explicit; an unexpectedly running excluded lane is rejected rather than hidden.
- Native Host service descriptors omit options publication/evidence workers in ES-only mode while retaining the native lifetime service. The shared passive reference endpoint remains available for calendar/reference facts.

The offline activation recorder proves the Host's source plan and command ordering, not exchange connectivity, live contract resolution, entitlement changes or a genuine live-market qualification. ES rollover persistence itself is covered separately by the application market-data tests.

An optional first argument can name an already-qualified native library for a no-feed constructor/demand-composition check. It is not required for the fixture qualification, and the JSON result explicitly reports whether that additional check ran.

Build/run with isolated output:

```powershell
dotnet build TomasAI.IFM.Application.MarketData.Rust/qualification/EsOnlyStartup/EsOnlyStartup.csproj --artifacts-path D:/IFM/Backtesting/EsOnlyQualification/native-build
dotnet D:/IFM/Backtesting/EsOnlyQualification/native-build/bin/EsOnlyStartup/debug/EsOnlyStartup.dll
```

The current qualification result and build log are stored at `D:/IFM/Backtesting/EsOnlyQualification/native-startup-qualification.json` and `native-build-result.log`. Development stays stopped and IN04 remains deferred.
