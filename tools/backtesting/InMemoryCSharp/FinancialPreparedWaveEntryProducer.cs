using System.Collections.Immutable;
using System.Security.Cryptography;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace Ifm.InMemoryCSharp;

public sealed record FinancialPreparedWaveItem(long OriginalRawOrdinal,EsDailySnapshotCaptureTrigger Trigger,
    EsDailySnapshotSourceView? SourceView,ImmutableArray<EsDailySnapshotAuxiliaryPublication> Auxiliary);
public sealed record FinancialPreparedWaveScope(Guid RunId,string Namespace,string EvaluationScopeId,string Contract,DateOnly Session,Guid NativeTradeEpoch,long LastPreparedRawOrdinal);

/// <summary>A finite data-authored C# ITI/milestone schedule, executed only after genuine source ACK.
/// The native source and independent paper exit monitor remain the existing actual financial owners.</summary>
public sealed class FinancialPreparedWaveEntryProducer : IFinancialNativeEntryProducer
{
    readonly FinancialOwnedInvocationEnvelope envelope;
    readonly FinancialRootFacade root;
    readonly SnapshotFinancialClock clock;
    readonly FinancialCausalWorkRegistry work;
    readonly FinancialNativeSourceOwners sources;
    readonly AttemptSupervisor owner;
    readonly EsDailyClockMapping mapping;
    readonly Dictionary<long,FinancialPreparedWaveItem[]> schedule;
    readonly HashSet<Guid> attempted=[];
    readonly SemaphoreSlim serial=new(1,1);
    readonly List<FinancialSnapshotGroupDispatch> dispatches=[];
    long raw;
    Guid sourceFrame;
    bool failed,sealedEntries;
    FinancialSealedSourceCut? sealedCut;
    FinancialRootFrameLease? retainedFailedLease;
    public ImmutableArray<FinancialSnapshotGroupDispatch> Completed=>dispatches.ToImmutableArray();

    public FinancialPreparedWaveEntryProducer(FinancialOwnedInvocationEnvelope envelope,FinancialRootFacade root,
        SnapshotFinancialClock clock,FinancialCausalWorkRegistry work,FinancialNativeSourceOwners sources,
        AttemptSupervisor owner,EsDailyClockMapping mapping,IReadOnlyList<FinancialPreparedWaveItem> items)
    {
        if(items.Count>4096||items.Any(i=>i.OriginalRawOrdinal<=0)||items.Select(i=>i.Trigger.OriginalTriggerId).Distinct().Count()!=items.Count)
            throw new InvalidDataException("FINANCIAL.MEMORY.FINITE_DISTINCT_TRIGGER_SCHEDULE_REQUIRED");
        work.RequireOriginalOwner(clock,owner);sources.RequireActualClock(clock);
        this.envelope=envelope;this.root=root;this.clock=clock;this.work=work;this.sources=sources;this.owner=owner;this.mapping=mapping;
        schedule=items.GroupBy(i=>i.OriginalRawOrdinal).ToDictionary(g=>g.Key,g=>g.ToArray());
    }
    public ValueTask OnActualSourceFrameAsync(FinancialOriginalSourceFrame actual,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(failed||sealedEntries||actual.Original.SourceOrdinal<=raw||actual.ActualCausalFrameId!=work.RequireCurrentRootFrame(clock,owner))
            throw new InvalidOperationException("FINANCIAL.MEMORY.ORDERED_SOURCE_FRAME_REQUIRED");
        raw=actual.Original.SourceOrdinal;sourceFrame=actual.ActualCausalFrameId;
        return ValueTask.CompletedTask;
    }
    public WorkerV2FinalCut ReadActualAcknowledgedCut()
    {
        if(sources.ObservedEpoch.HasUnconfirmedFrame||work.CaptureUsage().CurrentPendingCausalWork!=0)throw new InvalidOperationException("FINANCIAL.MEMORY.ACK_AND_QUIESCENCE_REQUIRED");
        var ack=sources.ObservedEpoch.Acknowledged.Last();
        return new(clock.GetUtcNow(),work.ReadQuiescentFrameSequence(),"ES.MBP10",checked((long)ack.OriginalRawOrdinal),ack.ActualApplySequence,"PreparedCSharpWaveBoundary",[new("ES.MBP10",checked((long)ack.OriginalRawOrdinal))]);
    }
    public async Task ExecutePreparedActionsAfterAcknowledgementAsync(CancellationToken token)
    {
        if(!await serial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.MEMORY.SERIAL_ENTRY_BUSY");
        try
        {
            if(failed||sealedEntries)throw new InvalidOperationException("FINANCIAL.MEMORY.ENTRY_CLOSED_NO_REPLAY");
            var cut=ReadActualAcknowledgedCut();var ack=sources.ObservedEpoch.Acknowledged.Last();
            if(cut.LastSourceOrdinal!=raw||ack.AvailableNs!=clock.GetTimestamp()||sourceFrame==Guid.Empty)throw new InvalidDataException("FINANCIAL.MEMORY.ACTUAL_OBSERVED_ACK_REQUIRED");
            if(!schedule.TryGetValue(raw,out var items))return;
            foreach(var item in items)
            {
                if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl control||control.RunId!=envelope.Subject.RunId||control.Generation!=envelope.Subject.ControlGeneration)
                    throw new InvalidOperationException("FINANCIAL.MEMORY.ORIGINAL_CONTROL_REQUIRED");
                await control.RequireAsync(WorkerEpochEffect.AdmitFrame,token).ConfigureAwait(false);
                if(!attempted.Add(item.Trigger.OriginalTriggerId))throw new InvalidOperationException("FINANCIAL.MEMORY.TRIGGER_ALREADY_ATTEMPTED_NO_REPLAY");
                var associated=ack.OriginalAssociations.SingleOrDefault(a=>a.NativeEpoch.ToString("D")==item.Trigger.SourceEpoch&&a.NativeOrdinal==item.Trigger.SourceOrdinal&&a.OriginalEventNs==item.Trigger.EventNs);
                if(associated is null||item.Trigger.KnowledgeCutNs!=ack.AvailableNs)throw new InvalidDataException("FINANCIAL.MEMORY.GENUINE_COMMITTED_NATIVE_COORDINATE_REQUIRED");
                var frame=work.BeginFrame(checked(work.ReadQuiescentFrameSequence()+1));
                using(work.EnterRoot(frame))
                {
                    var lease=await root.BindActualFinancialFrameAsync(token).ConfigureAwait(false);
                    try
                    {
                        var dispatched=await root.CaptureAndEvaluatePreparedInMemoryGroupAsync(item.Trigger,item.SourceView,item.Auxiliary,FinancialRootFacade.InMemorySourceClassification,"PreparedCSharpWave/"+item.Trigger.OriginalTriggerId.ToString("N"),token).ConfigureAwait(false);
                        await lease.DrainAndReleaseAsync(token).ConfigureAwait(false);await work.CompleteCurrentFrameAsync(token).ConfigureAwait(false);
                        dispatches.Add(dispatched);
                    }
                    catch{retainedFailedLease=lease;throw;}
                }
            }
        }
        catch{failed=true;throw;}
        finally{serial.Release();}
    }
    public async Task<FinancialSealedSourceCut> SealAndReadActualCutAsync(CancellationToken token)
    {
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if(sealedCut is not null)return sealedCut;
            sealedEntries=true;var cut=ReadActualAcknowledgedCut();
            if(!failed&&attempted.Count!=schedule.Values.Sum(a=>a.Length))throw new InvalidDataException("FINANCIAL.MEMORY.SCHEDULE_NOT_FULLY_OBSERVED");
            var path=Path.Combine(envelope.Worker.MutableDirectory,"prepared-csharp-wave-seal.json");
            WorkerV2Files.WriteImmutable(path,new{Contract="FinancialPreparedCSharpWaveSeal.v1",envelope.Subject,Cut=cut,SourceClassification=FinancialRootFacade.InMemorySourceClassification,Attempted=attempted.Count,Completed=dispatches.Count,StrategyReplayAllowed=false,Failed=failed});
            var bytes=WorkerV2Files.Read(path,1048576);
            return sealedCut=new(envelope.Subject,cut,new(path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes))));
        }
        finally{serial.Release();}
    }
}
