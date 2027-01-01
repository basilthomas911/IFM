using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit cold installation of nonfinancial sessions. Read never prepares a session,
/// resolves authority, initializes actors or falls back to a financial runtime.</summary>
public sealed class EsDailyNonfinancialLiveRuntimeProvider(
    EsDailyCanonicalLimits limits, string environmentNamespace, string evaluationScopeId)
    : IEsDailyTypedLiveRuntimeProvider
{
    readonly object gate = new();
    readonly Dictionary<(string Contract, DateOnly Session), EsDailyTypedLiveRuntime> sessions = [];
    public bool FinancialExecutionEnabled => false;
    public int InstalledSessions { get { lock (gate) return sessions.Count; } }
    public void Install(string contract, DateOnly session, EsDailyTypedWorkflowSession resident)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contract);
        ArgumentNullException.ThrowIfNull(resident);
        if (!resident.HasPreparedContext)
            throw new InvalidOperationException("ES_DAILY.LIVE.COLD_PREPARED_CONTEXT_REQUIRED");
        lock (gate)
        {
            if (sessions.TryGetValue((contract, session), out var prior))
            {
                if (ReferenceEquals(prior.Session, resident)) return;
                throw new InvalidOperationException("ES_DAILY.LIVE.SESSION_ALREADY_INSTALLED");
            }
            if (sessions.Count >= 8) throw new InvalidOperationException("ES_DAILY.LIVE.SESSION_CAPACITY");
            if (resident.EvaluationCount != 0 || sessions.Values.Any(v => ReferenceEquals(v.Session, resident)))
                throw new InvalidOperationException("ES_DAILY.LIVE.FRESH_SESSION_REQUIRED");
            sessions.Add((contract, session), EsDailyTypedLiveRuntime.CreateNonfinancial(
                resident, limits, "Explicit.IN04.NonfinancialOnly.v1"));
        }
    }
    public EsDailyTypedLiveRuntime? Read(EsDailySnapshotCaptureTrigger trigger)
    {
        if (trigger.Namespace != environmentNamespace || trigger.EvaluationScopeId != evaluationScopeId ||
            trigger.InstrumentFacts?.Value is not { } instrument || instrument.Contract.Value is not { } contract ||
            !DateOnly.TryParseExact(instrument.ValueDate.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var session)) return null;
        lock (gate) return sessions.GetValueOrDefault((contract, session));
    }
}

/// <summary>Immutable owner publications installed outside evaluation. Read never decodes or does I/O.</summary>
public sealed class EsDailyLiveAuxiliaryMemory(int capacity = 128)
{
    readonly object gate = new();
    readonly List<EsDailySnapshotAuxiliaryPublication> publications = [];
    public int Count { get { lock (gate) return publications.Count; } }
    public void Publish(EsDailySnapshotAuxiliaryPublication publication)
    {
        ArgumentNullException.ThrowIfNull(publication);
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        lock (gate)
        {
            publications.Add(publication);
            if (publications.Count > capacity) publications.RemoveAt(0);
        }
    }
    public ImmutableArray<EsDailySnapshotAuxiliaryPublication> Read(EsDailySnapshotCaptureTrigger trigger)
    {
        if (trigger.KnowledgeCutNs is not { } cut || trigger.EventNs is not { } eventNs) return [];
        var contract = trigger.InstrumentFacts?.Value?.Contract.Value;
        var session = trigger.InstrumentFacts?.Value?.ValueDate.Value;
        lock (gate)
        {
            var output = ImmutableArray.CreateBuilder<EsDailySnapshotAuxiliaryPublication>();
            foreach (var publication in publications)
                if (publication.Namespace == trigger.Namespace && publication.EvaluationScopeId == trigger.EvaluationScopeId &&
                    publication.Contract == contract && publication.SessionDate == session &&
                    publication.AvailableNs <= cut && publication.EffectiveFromNs <= eventNs)
                    output.Add(publication);
            return output.ToImmutable();
        }
    }
}

/// <summary>Actual retained native/market/indicator facts and cached preparation. No financial data request,
/// preparation scheduling, encoding or hashing belongs to capture.</summary>
public sealed class EsDailyTypedLiveSourceReader(
    EsDailyFactOnlyNativeMemory native, EsDailyLiveAuxiliaryMemory installed,
    EsDailySnapshotPreparationMemory preparation, EsDailySnapshotMarketMemory market,
    EsDailyEmaProvenanceMemory provenance, MarketConditionCalendarFactsCache calendar)
    : IEsDailySnapshotSourceViewReader
{
    public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger) =>
        native.ReadRuntime(trigger, provenance, market);
    public ImmutableArray<EsDailySnapshotAuxiliaryPublication> ReadAuxiliary(EsDailySnapshotCaptureTrigger trigger)
    {
        var output = installed.Read(trigger).ToBuilder();
        if (trigger.KnowledgeCutNs is not { } cut || trigger.InstrumentFacts?.Value is not { } instrument ||
            instrument.Contract.Value is not { } contract ||
            !DateOnly.TryParseExact(instrument.ValueDate.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)) return output.ToImmutable();
        output.AddRange(preparation.ReadRuntimeAuxiliary(trigger, contract, date, cut));
        if (market.ReadRuntime(trigger, contract, date, cut) is { } publication) output.Add(publication);
        if (EsDailySnapshotCalendarPublication.ReadRuntime(calendar, trigger, contract, date, output) is { } calendarPublication)
            output.Add(calendarPublication);
        return output.ToImmutable();
    }
}

/// <summary>Source-only consumption: no financial consumer or durable executable input queue.</summary>
public sealed class EsDailyNonfinancialOrderedSourceConsumer(
    EsDailyFactOnlyNativeIntake facts, IEsDailyNativePriceObservationIngress milestones) : IEsDailyOrderedSourceConsumer
{
    public async ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token)
    {
        await facts.ConsumeAsync(sources, token).ConfigureAwait(false);
        facts.PublishAcceptedPriceObservations(sources, milestones, token);
    }
}
