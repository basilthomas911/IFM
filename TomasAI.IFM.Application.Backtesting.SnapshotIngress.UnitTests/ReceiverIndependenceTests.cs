using System.Reflection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
public sealed class ReceiverIndependenceTests
{
    sealed class Ingress:IEsDailyLiveCompletionIngress
    {
        public int Snapshots {get;private set;}
        public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(FuturesItiSignalGeneratedCompleteEvent completion,CancellationToken token=default){Snapshots+=4;return ValueTask.FromResult(new EsDailySnapshotIngressReceipt("Dispatched",4,4));}
    }
    sealed class Container(Ingress ingress):IContainerInstance{public T Resolve<T>() where T:class=>typeof(T)==typeof(IEsDailyLiveCompletionIngress)?(T)(object)ingress:throw new InvalidOperationException("Unrelated publication service unavailable");}
    public class ContextProxy:DispatchProxy
    {
        public IContainerInstance? Container {get;set;}
        protected override object? Invoke(MethodInfo? targetMethod,object?[]? args)=>targetMethod?.Name=="get_Container"?Container:throw new InvalidOperationException("Unrelated publication context unavailable");
    }
    sealed class NotificationFailureLogger:ILogger<FuturesItiSignalEventActor>
    {
        int calls;public bool IsEnabled(LogLevel level)=>true;public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
        public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter){if(++calls>1)throw new InvalidOperationException("Notification logging unavailable");}
    }
    [Fact]public async Task NormalReceiverAttemptsAllSnapshotsBeforeUnrelatedNotificationFailure()
    {
        var ingress=new Ingress();var context=DispatchProxy.Create<IEventActorContext<FuturesItiSignalEventActor>,ContextProxy>();((ContextProxy)(object)context).Container=new Container(ingress);
        var status=DispatchProxy.Create<IStatusConsoleWriter,ContextProxy>();
        var completion=new FuturesItiSignalGeneratedCompleteEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EntityId=new("ES20261218",new DateOnly(2026,11,4),TimeFrameType.Daily),FuturesItiSignal=new FuturesItiSignalV2ReadModel{ContractId="ES20261218",IntrinsicPrice=double.NaN}};
        await Assert.ThrowsAnyAsync<Exception>(()=>completion.ExecuteAsync(context,status,new NotificationFailureLogger()).AsTask());
        Assert.Equal(4,ingress.Snapshots);
    }
}
