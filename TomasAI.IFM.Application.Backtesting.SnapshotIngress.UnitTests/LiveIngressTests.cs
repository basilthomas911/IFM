using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class LiveIngressTests
{
    sealed class Consumer:IEsDailySnapshotCommandConsumer{public List<EvaluateEsDailyStrategySnapshotCommand> Commands{get;}=[];public ValueTask EvaluateAsync(EvaluateEsDailyStrategySnapshotCommand c,CancellationToken token=default){Commands.Add(c);return ValueTask.CompletedTask;}}
    sealed class Clock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
    sealed class PublishedSource(long availableNs):IEsDailySnapshotSourceViewReader
    {
        public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger t)=>new(t.SourceEpoch!,t.SourceOrdinal!.Value,availableNs,
            EsDailySnapshotCapture.Capture(t,null,new(128,4*1024*1024,100000)).ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>s with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){BundleId=EsDailySnapshotCapture.Text("original-publication")})}));
    }
    static FuturesItiSignalGeneratedCompleteEvent Completion(DateTime? intrinsicTime=null)
    {
        var now=new DateTime(2026,11,4,21,0,0,DateTimeKind.Utc);var date=new DateOnly(2026,11,4);
        return new(){StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EntityId=new("ES20261218",date,TimeFrameType.Daily),EventSource="original-source",ReceivedOn=now.AddTicks(10),CreatedOn=now.AddTicks(2),
            SourceCursor=new("dataset",1,42,Guid.NewGuid(),1407,17,now,now.AddTicks(10)),JournalSequence=81,
            FuturesItiSignal=new(){ContractId="ES20261218",ValueDate=date,TimePeriod=TimeFrameType.Daily,SequenceId=999999,IntrinsicTime=intrinsicTime??now,IntrinsicPrice=BitConverter.UInt64BitsToDouble(0x7ff8000000000042UL)}};
    }
    static ServiceProvider Services(Consumer? consumer=null)
    {
        var services=new ServiceCollection();services.AddLogging();if(consumer is not null)services.AddSingleton<IEsDailySnapshotCommandConsumer>(consumer);
        services.AddEsDailySnapshotCapture(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"AppSettings:EsDailySnapshot:Namespace","test"},{"AppSettings:EsDailySnapshot:EvaluationScopeId","scope"}}).Build(),"Test");return services.BuildServiceProvider();
    }
    [Fact]public async Task RealCompositionCapturesAfterHoursWithNoFinancialServicesAndReportsUnboundConsumer()
    {
        using var services=Services();var result=await services.GetRequiredService<IEsDailyLiveCompletionIngress>().ReceiveAsync(Completion());
        Assert.Equal(4,result.SnapshotCount);Assert.Equal(4,result.DispatchAttempts);Assert.Equal("TechnicalDispatchFailure",result.Disposition);
        Assert.All(result.Failures,e=>Assert.Equal(nameof(NotSupportedException),e.Category));
    }
    [Fact]public async Task OriginalSourceAndPublicationSurviveActualCoreNormalizationWithoutPriceCoercion()
    {
        var consumer=new Consumer();using var services=Services(consumer);var completion=Completion();
        var result=await services.GetRequiredService<IEsDailyLiveCompletionIngress>().ReceiveAsync(completion);
        Assert.Equal("Dispatched",result.Disposition);Assert.Equal(4,consumer.Commands.Count);
        foreach(var command in consumer.Commands){var s=command.Snapshot;Assert.Equal(completion.CommandId,s.Identity.OriginalTriggerId);Assert.Equal(completion.Id.ToString("D"),s.Trigger.Value!.PublicationId.Value);Assert.Equal("7ff8000000000042",s.Trigger.Value.Price.Value!.BitsHex);Assert.Equal("1407",s.ObservationCut.Value!.SourceOrdinal.Value!.ExactText);Assert.Equal(completion.SourceCursor!.Epoch.ToString("D"),s.ObservationCut.Value.SourceEpoch.Value);Assert.Equal("ES20261218",s.InstrumentSession.Value!.Contract.Value);Assert.NotEqual(s.ObservationCut.Value.SignalCreatedNs.Value,s.ObservationCut.Value.OriginalCreatedOnNs.Value);}
    }
    [Theory][InlineData(FuturesItiDeliveryOrigin.LiveIntake,4)][InlineData(FuturesItiDeliveryOrigin.CaseFeedIntake,4)][InlineData(FuturesItiDeliveryOrigin.OperationalRecovery,0)][InlineData(FuturesItiDeliveryOrigin.Unknown,0)]
    public async Task ActualCoreNormalizerFencesProducerDeliveryProvenance(FuturesItiDeliveryOrigin origin,int attempts)
    {
        var consumer=new Consumer();using var services=Services(consumer);var source=Completion() with{StrategyDelivery=origin};
        var receipt=await services.GetRequiredService<IEsDailyLiveCompletionIngress>().ReceiveAsync(source);
        Assert.Equal(attempts,receipt.DispatchAttempts);Assert.Equal(attempts,consumer.Commands.Count);
        if(attempts==0)Assert.Equal("NonExecutableDelivery",receipt.Disposition);
        if(origin==FuturesItiDeliveryOrigin.Unknown)Assert.Contains(receipt.Failures,x=>x.Category=="UnknownProducerProvenance");
    }
    [Fact]public async Task UnspecifiedOriginalTimeIsMissingAndRawEvidenceSurvives()
    {
        var consumer=new Consumer();using var services=Services(consumer);var completion=Completion(new DateTime(2026,11,4,9,30,0,DateTimeKind.Unspecified));
        await services.GetRequiredService<IEsDailyLiveCompletionIngress>().ReceiveAsync(completion);
        Assert.All(consumer.Commands,c=>{Assert.Null(c.Snapshot.ObservationCut.Value!.SignalCreatedNs.Value);Assert.Contains("Unspecified",c.Snapshot.Trigger.RawDiagnostic);});
    }
    [Theory][InlineData(-1,true)][InlineData(1,false)]
    public async Task PublicationAvailabilityUsesPhysicalCaptureCutNotOriginalMarketArrival(int publicationOffsetNs,bool available)
    {
        var completion=Completion();var consumer=new Consumer();var capture=completion.ReceivedOn.AddSeconds(1);
        var cut=checked((capture.Ticks-DateTime.UnixEpoch.Ticks)*100);
        var services=new ServiceCollection();services.AddLogging();services.AddSingleton<TimeProvider>(new Clock(new DateTimeOffset(capture)));
        services.AddSingleton<IEsDailySnapshotSourceViewReader>(new PublishedSource(cut+publicationOffsetNs));services.AddSingleton<IEsDailySnapshotCommandConsumer>(consumer);
        services.AddEsDailySnapshotCapture(new ConfigurationBuilder().Build(),"Test");using var provider=services.BuildServiceProvider();
        var ingress=provider.GetRequiredService<IEsDailyLiveCompletionIngress>();await ingress.ReceiveAsync(completion);
        Assert.All(consumer.Commands,c=>Assert.Equal(available?EsDailyFieldStatus.Present:EsDailyFieldStatus.NotAvailableAtCapture,c.Snapshot.Configuration.Status));
        Assert.All(consumer.Commands,c=>Assert.Equal(cut.ToString(System.Globalization.CultureInfo.InvariantCulture),c.Snapshot.ObservationCut.Value!.KnowledgeCutNs.Value!.ExactText));
        Assert.Equal("Duplicate",(await ingress.ReceiveAsync(completion)).Disposition);
    }
}
