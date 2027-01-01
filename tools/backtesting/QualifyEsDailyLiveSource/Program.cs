using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using IFM.Qualification.EsDailyLiveSource;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

if(args.Length==2&&args[0]=="--inspect-live-preparation")return await LivePreparationControl.InspectAsync(args[1]);
if(args.Length==2&&args[0]=="--prepare-live")return await LivePreparationControl.RunAsync(args[1]);
if(args.Length==2&&args[0]=="--live-source")return await LiveSourceQualification.RunAsync(args[1]);
if(args.Length==2&&args[0]=="--live-connectivity")return await LiveConnectivity.RunAsync(args[1]);
if (args.Length != 1) throw new ArgumentException("One explicit IN04 CaseFeed qualification request is required.");
var request = QualificationRequest.Read(args[0]);
request.Validate();
var cold = Stopwatch.StartNew();
var bytes = File.ReadAllBytes(request.PayloadPath);
var actualHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
if (!actualHash.Equals(request.PayloadSha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Prepared payload pin changed.");
var payload = JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes, BacktestingPreparedConfigurationValidation.Json)
    ?? throw new InvalidDataException("Prepared payload missing.");
var prepared = new PreparedCaseFeed(payload, request.MaximumRows, request.OriginalPrefixCsvPath);
var clock = new CaseFeedClock();
clock.Advance((prepared.WarmupRows.IsEmpty ? prepared.Rows[0] : prepared.WarmupRows[0]).Trade.AvailableNs);
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "IN04Qualification", DisableDefaults = true });
builder.Logging.ClearProviders();
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["AppSettings:EsDailySnapshot:Namespace"] = prepared.Namespace,
    ["AppSettings:EsDailySnapshot:EvaluationScopeId"] = prepared.EvaluationScope,
    ["AppSettings:EsDailySnapshot:FinancialExecutionEnabled"] = "false",
    ["AppSettings:IntrinsicTimeStrategyWorkflow:ExecuteDevelopmentOpenings"] = "false"
});
builder.Services.AddSingleton<TimeProvider>(clock);
builder.Services.AddSingleton<IMarketSessionCalendar>(new CmeFuturesMarketSessionCalendar());
builder.Services.AddEsDailyNonfinancialLiveSource(builder.Configuration, "IN04Qualification");
builder.Services.AddSingleton(new BacktestingPreparedMarketProjection(
    new(prepared.Scope,prepared.Scope,1,payload.SessionDate,actualHash,payload,bytes.Length),prepared.Rows[0].MarketRow));
builder.Services.AddSingleton<CaseFeedSourceView>();
builder.Services.Replace(ServiceDescriptor.Singleton<IEsDailySnapshotSourceViewReader>(sp=>sp.GetRequiredService<CaseFeedSourceView>()));
EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(builder.Services);
var serviceTypes = builder.Services.Select(s => s.ServiceType.FullName ?? s.ServiceType.Name).Order().ToArray();
using var host = builder.Build();
var runtime = host.Services.GetRequiredService<EsDailyNonfinancialLiveRuntimeProvider>();
var resident = prepared.CreateResident(clock, request.ImplementationCompatibility);
runtime.Install(prepared.Source.Contract, payload.SessionDate, resident);
host.Services.GetRequiredService<EsDailyLiveAuxiliaryMemory>().Publish(prepared.Auxiliary);
var memory = host.Services.GetRequiredService<EsDailyTypedLiveOutcomeMemory>();
var recorder = new OutcomeRecorder();
memory.Reported += recorder.Observe;
var consumer = host.Services.GetRequiredService<IEsDailyOrderedSourceConsumer>();
var originalFacts = host.Services.GetRequiredService<EsDailyFactOnlyNativeMemory>();
var factIntake = host.Services.GetRequiredService<EsDailyFactOnlyNativeIntake>();
// Cold, explicitly historical publications; these new technical IDs are not original live EMA events.
var emaProvenance = host.Services.GetRequiredService<EsDailyEmaProvenanceMemory>();
foreach (var publication in prepared.ModeledEmaPublications) emaProvenance.Observe(publication);
var live = host.Services.GetRequiredService<IEsDailyLiveCompletionIngress>();
var entryOwner = host.Services.GetRequiredService<EsDailyTypedLiveSnapshotIngress>();
var marketSource = host.Services.GetRequiredService<CaseFeedSourceView>();
async Task WaitForActualIdle(CancellationToken token)
{
    // Qualification pacing only: never advance the recorded clock while a just-observed wave
    // is still releasing its slot. The production source pump never calls this helper.
    using var bounded = CancellationTokenSource.CreateLinkedTokenSource(token);
    bounded.CancelAfter(TimeSpan.FromSeconds(5));
    while (entryOwner.IsEvaluating) await Task.Delay(1, bounded.Token).ConfigureAwait(false);
}
var source = new HistoricalNativeSnapshotAdapter(new(prepared.Scope, payload.SessionDate, prepared.Source.Contract, "IN04.CaseFeed.FreshPartialSource.v1"),
    new() { SourceEpoch = prepared.Epoch, CaptureOnly = true, RthOpenUtc = PreparedCaseFeed.Utc(payload.Calendar.SessionOpenNs),
        FlattenUtc = PreparedCaseFeed.Utc(long.Parse(payload.Calendar.FlattenNs!.Value!.ExactText!, global::System.Globalization.CultureInfo.InvariantCulture)), SourceResolution = "RawTrades.v1" },
    new(128, 4 * 1024 * 1024, 100000), 64);
cold.Stop();
var sourceWatch = new Stopwatch();
var dispositions = new Dictionary<string, int>(StringComparer.Ordinal);
var sourceRows = 0; var warmupRows = 0; var itiEvents = 0; var milestoneRows = 0; var joined = false;
var retainedSourceRows = 0; var bullWaveRows = 0; var bearWaveRows = 0;
long? firstBullWaveOrdinal = null, firstBearWaveOrdinal = null;
string? failure = null;
using var deadline = new CancellationTokenSource(request.DeadlineMilliseconds);
var forbiddenBefore = EsDailyRuntimeHotPathScope.ForbiddenCalls;
try
{
    await host.StartAsync(deadline.Token);
    sourceWatch.Start();
    foreach (var item in prepared.WarmupRows)
    {
        deadline.Token.ThrowIfCancellationRequested(); var row = item.Trade; clock.Advance(row.AvailableNs);
        // Warm source facts only: no strategy dispatch, old ITI replay or milestone publication.
        using (EsDailyRuntimeHotPathScope.Enter()) await factIntake.ConsumeAsync([item.Command], deadline.Token);
        using (EsDailyRuntimeHotPathScope.Enter()) source.Observe(new(source.LastSessionOrdinal + 1, row.EventNs, row.Price, row.Quantity, item.Indicators)
            { OriginalSourceOrdinal = row.OriginalSourceOrdinal },
            new(prepared.Source.Provenance.AvailabilityModel, "1", prepared.Source.Provenance.SourceSha256, prepared.Source.Provenance.SourceSha256, row.AvailableNs), item.Presence);
        warmupRows++;
    }
    foreach (var item in prepared.Rows)
    {
        deadline.Token.ThrowIfCancellationRequested();
        var row = item.Trade;
        clock.Advance(row.AvailableNs);
        marketSource.Current = item.MarketRow;
        var count = recorder.Count;
        using (EsDailyRuntimeHotPathScope.Enter()) await consumer.ConsumeAsync([item.Command], deadline.Token);
        sourceRows++;
        originalFacts.TryRead(prepared.Epoch, row.OriginalSourceOrdinal, out var publication);
        if (publication is not null)
        {
            retainedSourceRows++;
            if (publication.Facts.BullWave is not null) { bullWaveRows++; firstBullWaveOrdinal ??= row.OriginalSourceOrdinal; }
            if (publication.Facts.BearWave is not null) { bearWaveRows++; firstBearWaveOrdinal ??= row.OriginalSourceOrdinal; }
        }
        if (publication?.MilestoneObservation is not null)
        {
            milestoneRows++;
            await recorder.WaitForChangeAsync(count, deadline.Token);
            await WaitForActualIdle(deadline.Token);
        }
        using (EsDailyRuntimeHotPathScope.Enter()) source.Observe(new(source.LastSessionOrdinal + 1, row.EventNs, row.Price, row.Quantity, item.Indicators)
            { OriginalSourceOrdinal = row.OriginalSourceOrdinal },
            new(prepared.Source.Provenance.AvailabilityModel, "1", prepared.Source.Provenance.SourceSha256, prepared.Source.Provenance.SourceSha256, row.AvailableNs), item.Presence);
        var signal = request.ItiClock == "Bull" ? source.CurrentSourceUpdate.BullSignal : source.CurrentSourceUpdate.BearSignal;
        if (signal is null) continue;
        itiEvents++;
        var completion = new FuturesItiSignalGeneratedCompleteEvent
        {
            Id = Guid.NewGuid(), CommandId = item.Command.CommandId, EntityId = item.Command.EntityId,
            SourceCursor = item.Command.SourceCursor, FuturesItiSignal = signal,
            CreatedOn = PreparedCaseFeed.Utc(row.EventNs), ReceivedOn = PreparedCaseFeed.Utc(row.ReceiveNs), GeneratedOnUtc = clock.GetUtcNow().UtcDateTime,
            StrategyDelivery = FuturesItiDeliveryOrigin.CaseFeedIntake,
            EventSource = "IN04.ExplicitHistoricalCaseFeed.NormalNativeDerivation.v1"
        };
        count = recorder.Count;
        var receipt = await live.ReceiveAsync(completion, deadline.Token);
        dispositions[receipt.Disposition] = dispositions.GetValueOrDefault(receipt.Disposition) + 1;
        if (receipt.Disposition == "TypedAdmitted") { await recorder.WaitForChangeAsync(count, deadline.Token); await WaitForActualIdle(deadline.Token); }
    }
}
catch (Exception error) { failure = error.GetType().Name + ": " + error.Message; }
finally
{
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    try { await host.StopAsync(stop.Token); joined = true; }
    catch (Exception error) { failure ??= "NormalStop: " + error.GetType().Name + ": " + error.Message; }
    sourceWatch.Stop();
    memory.Reported -= recorder.Observe;
}
var outcomes = recorder.Snapshot();
var invalidHashes = outcomes.Count(o => o.AnySnapshotHasContentHash);
var invalidFanout = outcomes.Count(o => o.Snapshots > 1);
var forbiddenDelta = EsDailyRuntimeHotPathScope.ForbiddenCalls - forbiddenBefore;
var selected = outcomes.Count(o => o.Snapshots == 1);
var routingErrors = outcomes.Count(o => o.RouteKind == "Error");
var workflowErrors = outcomes.Sum(o => o.Decisions.Count(QualificationOutcomeSemantics.IsError));
var passed = failure is null && joined && sourceRows == prepared.Rows.Length && warmupRows == prepared.WarmupRows.Length && factIntake.SourceFailures == 0 &&
    factIntake.PriceObservationDeliveryFailures == 0 && memory.ObserverFailures == 0 && invalidHashes == 0 && invalidFanout == 0 && forbiddenDelta == 0 &&
    !runtime.FinancialExecutionEnabled && dispositions.GetValueOrDefault("RoutingError") == 0 && routingErrors == 0 && workflowErrors == 0 && selected > 0;
Directory.CreateDirectory(request.OutputDirectory);
// Explicit cold evidence/export boundary, after the entry worker has joined; never audit or strategy transport.
var result = new
{
    Schema = "IFM.IN04.IsolatedNonfinancialCaseFeedQualification.v1", Passed = passed, Failure = failure,
    PhysicalRecordedAtUtc = DateTimeOffset.UtcNow, SourceClassification = "IndependentHistoricalDerivation.CaseFeed",
    GenuineLiveConnectionQualified = false, InWindowLiveWorkflowQualified = false, DevelopmentStarted = false,
    FinancialExecutionEnabled = runtime.FinancialExecutionEnabled, BrokerConstructed = false, DatabaseConnected = false, NatsConnected = false,
    ListeningPorts = Array.Empty<int>(), HostNormallyJoined = joined, request.PayloadPath, PayloadSha256 = actualHash,
    prepared.Source.Provenance, prepared.Source.Contract, payload.SessionDate, prepared.Epoch, prepared.Scope,
    ColdLoadAndCommandPreparationMilliseconds = cold.Elapsed.TotalMilliseconds, SourceHostMilliseconds = sourceWatch.Elapsed.TotalMilliseconds,
    request.DeadlineMilliseconds, SourceRows = sourceRows, ItiEvents = itiEvents, MilestoneRows = milestoneRows,
    WarmupRows = warmupRows, TotalSourceRows = warmupRows + sourceRows, request.OriginalPrefixCsvPath,
    WarmupMode = "Pinned genuine raw prefix through same factual calculators; zero strategy dispatch or saved seed import",
    EmaPublicationProvenance = "Original prepared values/flags/availability; explicitly historical-modeled new technical event/observation IDs",
    ImplementationCompatibility = request.ImplementationCompatibility,
    MarketProjection = "Same resident historical causal quote/trade/cohort/readiness/calendar projection; actual typed native owner unchanged",
    SelectedWorkflows = selected, Outcomes = outcomes.Length, RoutingErrors = routingErrors, WorkflowErrors = workflowErrors, Dispositions = dispositions, factIntake.SourceFailures,
    SourceDiagnostics = new { RetainedSourceRows = retainedSourceRows, BullWaveRows = bullWaveRows, BearWaveRows = bearWaveRows,
        FirstBullWaveOrdinal = firstBullWaveOrdinal, FirstBearWaveOrdinal = firstBearWaveOrdinal,
        RowsWithAtr = prepared.Rows.Count(r => r.Command.DailyAtr is not null),
        RowsWithUsableAtr = prepared.Rows.Count(r => r.Command.DailyAtr?.IsUsableAt(r.Command.ContractId, r.Command.Timestamp) == true) },
    factIntake.LastSourceFailure, factIntake.PriceObservationDeliveryFailures, factIntake.LastPriceObservationDeliveryFailure,
    memory.ObserverFailures, ForbiddenHotPathCalls = forbiddenDelta, SnapshotsWithContentHash = invalidHashes, MultiStrategyGroups = invalidFanout,
    NativeSeedRestored = false, PrefixQualification = prepared.WarmupRows.IsEmpty ? "Fresh partial CaseFeed prefix; original saved seed is deliberately not relabelled as a live owner." : "Genuine raw prewindow prefix calculated without strategy replay; saved seed state was not imported.",
    ItiDerivation = "Normal capture-only native calculator, explicit selected clock; normal completion adapter; no actor/live-publication claim.",
    PublicationClockPrecision = "Explicit CaseFeed modeled availability rounded up by at most99ns for DateTime100ns; original raw event/receive nanoseconds remain unchanged.",
    request.ItiClock, ServiceTypes = serviceTypes
};
await File.WriteAllBytesAsync(Path.Combine(request.OutputDirectory, "qualification.json"), JsonSerializer.SerializeToUtf8Bytes(result, new JsonSerializerOptions { WriteIndented = true }));
await File.WriteAllBytesAsync(Path.Combine(request.OutputDirectory, "outcomes.json"), JsonSerializer.SerializeToUtf8Bytes(outcomes, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(new { Passed = passed, SourceRows = sourceRows, Workflows = selected, HostNormallyJoined = joined, FinancialExecutionEnabled = false }));
return passed ? 0 : 2;
