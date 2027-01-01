# Genuine prepared Market Outlook

This is explicit cold preparation. It emits only `presentation-history.json` (normal BacktestingPreparedPresentationHistory) and `coverage.json`. It never imports a profile, mutates source/configuration, opens SQL, starts a host, evaluates strategies or executes financial work.

Build with `dotnet build PrepareMarketOutlook.csproj -p:ReferencePackage=ABSOLUTE_QUALIFIED_PACKAGE -o NEW_OUTPUT`. Its friend assembly name permits the existing pure internal event/calculation factories; no actor is started and no calculator arithmetic is copied. Keep this preparation executable outside the normal host package.

Invoke the DLL with one request JSON: PayloadPath, DailyOhlcPath, PriorFiveMinuteBarsCsv, PrefixFactsPath, SourceFactsPath, explicit ItiClock (Bull/Bear), OutputDirectory. Existing output directories are preserved.

Daily EMA/BB retain the original prior-daily OHLC and normal accumulators/provisional preview. RSI13/TDIStandard, ADX14 and MACD12/26/9 use normal current startup48 completed five-minute intervals, genuine prior bars/current-session raw trades and normal calculators. ADX follows normal startup history and14bar retained-state behavior.

ATR14 and five-minute EMA display read the SAME original published completed-cohort cache as the workflow. The existing one-second completion/availability rule is respected. ATR factory inputs hydrate the published checkpoint using the actual source ATR, genuine OHLC true range and preceding20 published ATR baseline; the normal factory creates the view. No48bar ATR reseed or final display-number replacement is used. Original research thresholds/economics stay unchanged.

VWAP uses normal CME18ET–17ET session boundaries, exact real prefix price-volume/counts through the first replay observation, and selected trades. VX uses the pinned declared original historical contract CSV; missing receive timestamps remain an explicit availability-model limitation. ITI comes only from source-only HistoricalNativeSnapshotAdapter with original seed/cohorts/rows. Explicit Bull/Bear display-clock provenance does not certify an unspecified single-clock live configuration.

Normal MarketOutlookComposer creates the shared view. Existing TradeSignalCompute receives a replay TimeProvider so historical timestamps and age-dependent calculations do not use the workstation clock. Output is causal15second presentation observations plus the last source observation. JSON occurs only in this explicit cold tool, not strategy execution.

SourceFactsPath accepts the versioned genuine all13 source inventory. PrefixFactsPath supplies original session OHLCV before replay. New data must be bound/imported as a new normal prepared revision by its owner after independent qualification. Frozen host packages and original evidence remain unchanged.
