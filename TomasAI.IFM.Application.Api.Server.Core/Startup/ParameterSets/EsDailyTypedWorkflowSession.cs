using System.Diagnostics;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyTypedEvaluation(EsDailyRuntimeGroupResult Runtime, TimeSpan CalculationElapsed, long CalculationAllocatedBytes);

/// <summary>One Run/session owns capture, prepared policies and opportunity claims. No transport, audit or executor belongs in this calculation.</summary>
public sealed class EsDailyTypedWorkflowSession
{
    readonly EsDailyRuntimeCaptureOwner capture = new();
    readonly Func<long> physicalNow;
    readonly EsDailyRuntimeImplementationCompatibility? compatibility;
    readonly string physicalClockDomain;
    EsDailyRuntimePreparedContext? prepared;
    EsDailyRuntimeWorkflow? workflow;
    int active;
    readonly Guid nonFinancialGeneration=Guid.NewGuid();
    EsDailyRouterFinancialCache? financialCache;
    public EsDailyStrategyRoutingResult Route(EsDailySnapshotCaptureTrigger trigger,EsDailyTypedSnapshotInputs inputs)
    {
        var request=EsDailyStrategyRoutingAdapter.BuildInput(trigger,inputs,nonFinancialGeneration,prepared);
        if(request.Financial is {} publication && publication.Binding==request.FinancialBinding && EsDailyStrategyRouter.ValidBinding(request.FinancialBinding))
        {
            var cache=Volatile.Read(ref financialCache);
            if(cache is null){var created=new EsDailyRouterFinancialCache(request.FinancialBinding!);cache=Interlocked.CompareExchange(ref financialCache,created,null)??created;}
            cache.Publish(publication);request=request with{Financial=cache.Read()};
        }
        return EsDailyStrategyRouter.Route(request);
    }

    public EsDailyTypedWorkflowSession(Func<long> physicalNow, EsDailyRuntimeImplementationCompatibility? compatibility = null, string physicalClockDomain = "PhysicalUtc")
    {
        ArgumentNullException.ThrowIfNull(physicalNow);
        ArgumentException.ThrowIfNullOrWhiteSpace(physicalClockDomain);
        this.physicalNow = physicalNow;
        this.compatibility = compatibility;
        this.physicalClockDomain = physicalClockDomain;
    }

    public long EvaluationCount { get; private set; }
    /// <summary>Technical readiness, not eligibility: a cold context may contain missing data.
    /// Live source admission must not decode policies on a signal.</summary>
    public bool HasPreparedContext => prepared is not null;

    /// <summary>Use already loaded immutable preparation. The supplied policy binding is owned by this session's
    /// serialized Run; financial refresh mutates its authority cache, so financial Runs must not share that cache.</summary>
    public EsDailyTypedWorkflowSession(EsDailyRuntimePreparedContext prepared, EsDailyRuntimePreparedPolicies policies,
        Func<long> physicalNow, string physicalClockDomain = "PhysicalUtc") : this(physicalNow, policies?.Compatibility, physicalClockDomain)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        ArgumentNullException.ThrowIfNull(policies);
        if (!ReferenceEquals(prepared, policies.Context)) throw new ArgumentException("Prepared policies must belong to this context.");
        this.prepared = prepared;
        workflow = new(policies, physicalNow, 256, physicalClockDomain);
    }

    public EsDailyTypedEvaluation Evaluate(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedSnapshotInputs inputs,
        CancellationToken token = default, IEsDailyRuntimeSourceAudit? sourceAudit = null, bool refreshFinancialAuthority = false)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(inputs);
        token.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            throw new InvalidOperationException("ES_DAILY.TYPED.GROUP_BUSY_NO_QUEUE");
        try
        {
            if (prepared is null)
            {
                // Preparation happens once, outside the computation scope. History is shared, never flattened per trigger.
                var facts = Enum.GetValues<EsDailyStrategyCode>().Select(strategy =>
                {
                    var value = inputs.Source is not null && inputs.Source.Targets.TryGetValue(strategy, out var actual)
                        ? actual : EsDailyRuntimeCaptureOwner.MissingFacts(trigger, strategy, "Exact source view unavailable.");
                    return EsDailySnapshotAuxiliaryCapture.Apply(value, trigger, inputs.Publications);
                });
                prepared = new(facts);
                workflow = new(new EsDailyRuntimePreparedPolicies(prepared, compatibility), physicalNow, 256, physicalClockDomain);
            }
            var preparedAudit = inputs.PreparedSource is { } raw ? new EsDailyTypedPreparedOriginAudit(raw, inputs.NativeOrigin, inputs.FinancialBlockReason, inputs.RamOrigin) : null;
            var routing=Route(trigger,inputs);
            var source=BindClaimContext(trigger,inputs.Source,routing);
            var group = capture.Capture(trigger, source, prepared, inputs.Publications, sourceAudit, preparedAudit, inputs.WaveFinancialInput,routing);
            if (!group.TryAdmit(capture) || !group.TryDispatch(capture))
                throw new InvalidOperationException("ES_DAILY.TYPED.ONE_SHOT_GROUP_REQUIRED");
            if (refreshFinancialAuthority) workflow!.RefreshCapturedFinancialAuthority(group);
            var started = Stopwatch.GetTimestamp();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var forbiddenBefore = EsDailyRuntimeHotPathScope.ForbiddenCalls;
            var result = workflow!.Evaluate(group, token);
            if (EsDailyRuntimeHotPathScope.ForbiddenCalls != forbiddenBefore)
                throw new InvalidOperationException("ES_DAILY.TYPED.RUNTIME_BOUNDARY_ATTEMPT");
            var elapsed = Stopwatch.GetElapsedTime(started);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            EvaluationCount++;
            return new(result, elapsed, allocated);
        }
        finally { Volatile.Write(ref active, 0); }
    }
    EsDailySnapshotSourceView? BindClaimContext(EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? source,EsDailyStrategyRoutingResult routing)
    {
        if(!routing.IsSelected||routing.Strategy is not{} strategy||source is null||!source.Targets.TryGetValue(strategy,out var snapshot))return source;
        var wave=strategy switch{EsDailyStrategyCode.MorningBull=>snapshot.MorningBull.Value?.Wave.Value,EsDailyStrategyCode.MorningBear=>snapshot.MorningBear.Value?.Wave.Value,EsDailyStrategyCode.AfternoonBullFade=>snapshot.AfternoonBullFade.Value?.Wave.Value,_=>snapshot.AfternoonBearExtension.Value?.Wave.Value};
        var session=trigger.InstrumentFacts?.Value;
        if(wave?.ClockId.Value is not{} clock||wave.Direction.Value is not{} direction||wave.Dc.Value?.SourceOrdinal.Value is not{} number||session?.Contract.Value is not{} contract||session.ValueDate.Value is not{} date||trigger.SourceEpoch is not{} epoch)return source;
        var ordinal=EsDailyRuntimeNumber.Parse(number);if(!ordinal.Parsed||ordinal.Type!=EsDailyNumericType.Int64)return source;
        var key=new EsDailyRuntimeOpportunityKey(trigger.Namespace,trigger.EvaluationScopeId,strategy,contract,date,epoch,clock,direction,ordinal.Int64);
        var claim=workflow!.ReadClaim(key);
        var alreadyConsumed=claim is not null||snapshot.PriorContext.Value?.KnownConsumed is{Status:EsDailyFieldStatus.Present,Value:{Value:true}};
        var prior=(snapshot.PriorContext.Value??new()) with{KnownConsumed=EsDailyField<EsDailyFlag>.Present(new(alreadyConsumed)),
            Predecessors=snapshot.PriorContext.Value?.Predecessors.Status==EsDailyFieldStatus.Present?snapshot.PriorContext.Value.Predecessors:EsDailyField<EsDailyResultReferences>.Present(new())};
        if(claim is not null)prior=prior with{ConsumptionReceipt=EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=EsDailySnapshotCapture.Text(claim.ReceiptId.ToString("D")),AvailableNs=EsDailySnapshotCapture.Number(claim.AvailableNs,"nanoseconds"),SourceId=EsDailySnapshotCapture.Text("Session.LocalOpportunityClaim.v1")})};
        return source with{Targets=source.Targets.SetItem(strategy,snapshot with{PriorContext=EsDailyField<EsDailyPriorContext>.Present(prior)})};
    }
}
