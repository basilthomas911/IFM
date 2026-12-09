using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.MarketData.Sessions;
using TomasAI.IFM.Application.ScheduledTask.Shared;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ServiceApi;
using TomasAI.IFM.Domain.SystemAdmin.Shared.ScheduledTask.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.ScheduledTask.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.ScheduledTask.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.ServiceApi;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class MarketCloseOperationsTests
{
    sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026,11,4,22,0,0,TimeSpan.Zero); }

    [Fact]
    public async Task NormalCloseReceiptsUseSharedBusinessClockAndBorrowRunAuthenticatedTransport()
    {
        var producer=Substitute.For<IActorProducer>(); var id=Guid.NewGuid();var clock=new Clock();
        producer.RequestAsync<CompleteScheduledTaskRunCommand,ScheduledTaskId,GuidResult>(default!,default!,default!,default).ReturnsForAnyArgs(new ServiceResult<GuidResult>(new GuidResult(id)));
        producer.RequestAsync<FailScheduledTaskRunCommand,ScheduledTaskId,GuidResult>(default!,default!,default!,default).ReturnsForAnyArgs(new ServiceResult<GuidResult>(new GuidResult(id)));
        producer.RequestAsync<RequestScheduledTaskRunCommand,ScheduledTaskId,GuidResult>(default!,default!,default!,default).ReturnsForAnyArgs(new ServiceResult<GuidResult>(new GuidResult(id)));
        producer.RequestAsync<RecordScheduledTaskRunAdmissionCommand,ScheduledTaskId,GuidResult>(default!,default!,default!,default).ReturnsForAnyArgs(new ServiceResult<GuidResult>(new GuidResult(id)));
        producer.RequestAsync<RecordScheduledTaskRunStartedCommand,ScheduledTaskId,GuidResult>(default!,default!,default!,default).ReturnsForAnyArgs(new ServiceResult<GuidResult>(new GuidResult(id)));
        await using var connections=new NatsConnectionManager();
        var close=new MarketCloseOperations(Substitute.For<IDbContextFactory>(),Substitute.For<IHostEnvironment>(),
            Substitute.For<IMarketDataFeedCommandApi>(),Substitute.For<IStrategyPositionCommandApi>(),producer,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Nats:Url","nats://127.0.0.1:14222"}}).Build(),
            NullLoggerFactory.Instance,connections,timeProvider:clock);
        var started=await close.BeginAsync(new(2026,11,4),clock.GetUtcNow().UtcDateTime,default);
        await close.CompleteAsync(id,default);await close.FailAsync(id,new InvalidOperationException("original failure"),default);
        await producer.Received(1).RequestAsync<RecordScheduledTaskRunStartedCommand,ScheduledTaskId,GuidResult>(Arg.Any<ActorSubject>(),
            Arg.Is<RecordScheduledTaskRunStartedCommand>(c=>c.StartedAtUtc==clock.GetUtcNow()&&c.OperationCommandId==started),Arg.Any<ScheduledTaskId>(),default);
        await producer.Received(1).RequestAsync<CompleteScheduledTaskRunCommand,ScheduledTaskId,GuidResult>(Arg.Any<ActorSubject>(),
            Arg.Is<CompleteScheduledTaskRunCommand>(c=>c.FinishedAtUtc==clock.GetUtcNow()&&c.OperationCommandId==id),Arg.Any<ScheduledTaskId>(),default);
        await producer.Received(1).RequestAsync<FailScheduledTaskRunCommand,ScheduledTaskId,GuidResult>(Arg.Any<ActorSubject>(),
            Arg.Is<FailScheduledTaskRunCommand>(c=>c.FinishedAtUtc==clock.GetUtcNow()&&c.Detail=="original failure"),Arg.Any<ScheduledTaskId>(),default);
        // An anonymous replacement loses restricted replay credentials. Verify
        // the production adapter retains the actual process-owned manager.
        var completion=typeof(MarketCloseOperations).GetField("completion",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(close)!;
        Assert.Contains(typeof(ScheduledTaskEventCompletion).GetFields(BindingFlags.NonPublic|BindingFlags.Instance),
            field=>field.FieldType==typeof(NatsConnectionManager)&&ReferenceEquals(connections,field.GetValue(completion)));
        Assert.Null(await connections.ProbeAsync()); // no transport opened by construction/receipts
    }
}

