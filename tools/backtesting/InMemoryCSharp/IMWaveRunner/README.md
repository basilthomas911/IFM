# Prepared C# wave runner

This candidate runner consumes loaded immutable V33 controlled-source data. It does not start Development, Docker, a broker, PostgreSQL or NATS. Its standalone result is nonfinancial: approved intent is never reported as a submitted/filled trade or durable PnL.

`PreparedContextLoader.Load<EsDailyStrategySnapshot>` verifies explicitly supplied input pins; `PreparedWave` decodes the bounded original MBP10 source and ATR calibration once. Source, future tape and calibration must identify the same source/session. A bounded supplemental decode retains original level-zero bid/ask sizes omitted by the older exit-only DTO. Subsequent source/view reads use memory only.

`WaveRunner.RunAsync` owns a fresh source epoch, scope, C# factual calculation, volatile selection coordinator, normal serialized entry worker, replay clock and bounded sink. Prefix records before the opening are factual warmup only. At/after the opening, actual C# ITI outputs and uncovered native milestones each create four fresh snapshots and twenty linked decisions through the same five policies. No eligibility or accepted decision is used during capture. Source trade ordinal and original MBP10 raw ordinal remain distinct after quote-only rows.

Prepared configuration/history/guard/catalog/reference bindings remain immutable. Recognized legacy clock spellings `Bull.ATRmax10`/`Bear.Fixed15` are projected to the existing canonical Bull/Bear branch identifiers in a separate copy; originals remain unchanged. Source wave facts and pressure use existing C# factual implementations, rather than opening-wave copies. Original MBP10 quote/trade observations use the normal market publication adapter with their original times, sequence and sizes. Feed-health and five-minute cohorts retain original cuts; the runner never refreshes timestamps to manufacture readiness.

Later diagnostic triggers can report unavailable inputs when an old fixture supplies only opening-time market/cohort data. Those are not accepted happy No Trade outcomes. Optional **PreparedPublications v2** resolves the controlled fixture's continuing observations before execution: declared feed health, fixed session calendar and economic-calendar observations at source cuts, plus completed-five-minute calibration publications. They are distinct synthetic inputs with a frozen package hash; no old receipt receives a new timestamp during replay. The entire original initial current cohort, including permitted publisher-clock skew, remains unchanged. Later cohorts become visible only at their declared availability. The financial host supplies actual current financial observations/configuration; an earlier-run observation cannot acquire authority by changing its ID.

The CLI's physical deadline starts before loading and covers result serialization/flush. Logical time advances without pacing, processing earlier timers first. Each selection group gets its own physical deadline. A coarse 50 ms sampler reports idle private memory, sampled peak and increment separately; cumulative allocation is not peak memory. Evidence streams directly through gzip with a 16 MiB compressed-output limit, without constructing a giant JSON string.

```powershell
dotnet IMWaveRunner.dll <final-case-directory> <new-result.json.gz> <IM00-frozen-profile.json>
```

The final argument verifies independently declared case/source/calibration/oracle and loaded reference modules. Omitting it is diagnostic only: pins are observed from selected files, not independently frozen. Neither mode qualifies financial durability.

Preparation-only authoring refuses overwrites:

```powershell
dotnet IMWaveRunner.dll --prepare-publications <case-directory> <new-publications.json> <frozen-profile>
```

Load the returned pin with `PreparedPublicationDataset.Load(pin, context)`, then construct `new PreparedWave(context, publications)`. Newly compiled policy packages use `PreparedPolicyProjection.CreateFromRecipeAsync` and the three-argument constructor with projected bindings. This calls normal author/catalog/resolver/projection functions without manually patching implementation identities. `UseCandidatePolicy=true` selects candidate modules while preserving default V33 references.

`FinancialSchedule.Prepare(PreparedWave, FinancialPreparedWaveScope)` derives a finite immutable schedule entirely from loaded data, binding new IDs to the actual run namespace, native epoch and exact trade ordinal. It refuses a startup cut already past the opening. The owning producer verifies each item against genuine acknowledged/committed native source associations, performs normal capture, overlays current owner/configuration and invokes the five operators. The schedule supplies no ACK, grant, fill or flatness assertion.

Focused tests verify operation after private input paths are renamed, fresh IDs, exact coordinates, unchanged baseline, missed-opening refusal and contract/session isolation. Full lifecycle/durability requires separate financial-host qualification.
