using System.Collections.Concurrent;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using Ifm.SnapshotFeedPublicationBridge;

namespace Ifm.SnapshotFeedPublicationBridge.UnitTests;
internal sealed class BridgeFixture
{
    internal static readonly DateOnly Day=new(2026,11,4);
    internal static readonly DateTime At=new(2026,11,4,14,29,0,DateTimeKind.Utc);
    internal static readonly EsDailyCanonicalLimits Limits=new(128,1_048_576,100000);
    internal readonly Guid Epoch=Guid.NewGuid();
    internal readonly ReplayGeneration Identity=new(Guid.NewGuid(),1);
    internal readonly ReplayTimeProvider Clock;
    internal readonly ReplayCausalBarrier Barrier;
    internal readonly NonFinancialFeedPublicationBridge Bridge;
    internal readonly ConcurrentQueue<EvaluateEsDailyStrategySnapshotCommand> Captured=[];
    internal readonly FeedPublicationBinding Binding;
    internal BridgeFixture(Func<FeedPublicationBinding,FeedPublicationBinding>? change=null,Func<IEsDailyLiveCompletionIngress,IEsDailyLiveCompletionIngress>? wrap=null)
    {
        Clock=new(At.AddHours(4),Identity,128);Barrier=new(Identity,128);
        Binding=new("ES20261218",Day,Epoch,1,1234,"native-accepted-generation",1);
        if(change is not null)Binding=change(Binding);
        Bridge=new(Binding,Clock,Barrier,new CmeFuturesMarketSessionCalendar(),SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,Limits),Limits,
            (native,market,clock)=>{
                var ingress=new EsDailyLiveSnapshotIngress(new EsDailySnapshotIngress(new Reader(native,market),new Dispatcher(Captured),Mapping,Limits,128),clock,"ControlledFeedComponent","NoFinancialOwner");
                return wrap is null?ingress:wrap(ingress);
            });
    }
    internal GenerateFuturesItiSignalCommand Source(int ordinal,decimal price,DateTime? time=null)
    {
        var at=time??At.AddSeconds(ordinal-1);var cursor=new FuturesItiSourceCursor("GLBX.MDP3",1,1234,Epoch,ordinal,ordinal,at,at);
        var obs=new EsMorningFrozenObservation{SourceId=Guid.NewGuid(),EventTimestampNanoseconds=Ns(at),Size=1,ContractVerified=true,TradeUsable=true,
            EmaObservationId=Guid.NewGuid(),Ema20=6000,Ema50=6010,Ema200=6020,EmaBarEndUtc=at.AddMinutes(-5),EmaPublishedAtUtc=at.AddMinutes(-5).AddSeconds(1)};
        return new("ES20261218",Day,TimeFrameType.Daily,at,(double)price,0){StrategyDelivery=FuturesItiDeliveryOrigin.CaseFeedIntake,
            SourceCursor=cursor,InputsFrozen=true,VerifiedEpochStart=ordinal==1,CommandId=EsDailyNativeCommandFactory.SourceIdentity("ES20261218",Day,cursor),
            EsDailyInputs=new(obs,new DailyItiAtrThreshold("ES20261218",10,at.AddMinutes(-5),at.AddMinutes(-5).AddSeconds(1),ordinal),Day)};
    }
    internal FuturesItiSignalGeneratedCompleteEvent Completion(GenerateFuturesItiSignalCommand command)=>new(){StrategyDelivery=FuturesItiDeliveryOrigin.CaseFeedIntake,
        Id=Guid.NewGuid(),CommandId=command.CommandId,EntityId=new("ES20261218",Day,TimeFrameType.Daily),EventSource="ControlledNativeCompletion",
        SourceCursor=command.SourceCursor,ReceivedOn=Clock.GetUtcNow().UtcDateTime,CreatedOn=Clock.GetUtcNow().UtcDateTime,
        FuturesItiSignal=new(){ContractId="ES20261218",ValueDate=Day,TimePeriod=TimeFrameType.Daily,IntrinsicTime=command.Timestamp,IntrinsicPrice=command.FuturesPrice}};
    internal FuturesMarketSourceObservation Market(decimal price,long publication=1,DateTimeOffset? available=null)=>new("ES20261218",Day,Binding.MarketGeneration,publication,
        available??Clock.GetUtcNow(),available??Clock.GetUtcNow(),new("ES20261218",1234,1,TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures,Day,
            new(price-.25m,3,price+.25m,4,1,1,publication,Clock.GetUtcNow(),Clock.GetUtcNow()),new(price,1,publication,Clock.GetUtcNow(),Clock.GetUtcNow())),
        new(true,true,Binding.MarketGeneration,Day,Clock.GetUtcNow(),publication),"ActualAcceptedPublicationFixture",Guid.NewGuid(),new('a',64));
    internal AcceptedFeedPublications Wave()
    {
        var sources=new[]{Source(1,6000),Source(2,5985),Source(3,6000),Source(4,6001.5m)};
        return new(sources.ToImmutableArray(),[Market(6001.5m)],[Completion(sources[^1])]);
    }
    internal async Task<FeedPublicationReceipt> Dispatch(AcceptedFeedPublications input,long sequence=1)
    {
        var root=Barrier.BeginFrame(Identity,sequence);
        using var frame=Clock.EnterReplayFrame(Identity.RunId,Clock.WorkerGenerationId,root.FrameId);
        var result=await Bridge.DispatchAsync(root,input);root.CompleteAfterDurableEffectsRegistered();return result;
    }
    static long Ns(DateTime at)=>checked((at.Ticks-DateTime.UnixEpoch.Ticks)*100);
    static EsDailyClockMapping Mapping(EsDailySnapshotCaptureTrigger trigger)=>new("Component.IdentityClock.v1","1","source","scenario","physical",N(0),N(0),N(1),N(1));
    static EsDailyNumber N(long value)=>new(EsDailyNumericType.Int64,"nanoseconds","ControlledComponent",ExactText:value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    sealed class Reader(EsDailyFactOnlyNativeMemory native,EsDailySnapshotMarketMemory market):IEsDailySnapshotSourceViewReader
    {
        public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>native.Read(trigger,Limits,null,market);
        public ImmutableArray<EsDailySnapshotAuxiliaryPublication> ReadAuxiliary(EsDailySnapshotCaptureTrigger trigger)
        {var p=market.Read(trigger,"ES20261218",Day,trigger.KnowledgeCutNs!.Value);return p is null?[]:[p];}
    }
    sealed class Dispatcher(ConcurrentQueue<EvaluateEsDailyStrategySnapshotCommand> commands):IEsDailySnapshotCommandDispatcher
    {public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token){token.ThrowIfCancellationRequested();commands.Enqueue(command);return ValueTask.CompletedTask;}}
}
