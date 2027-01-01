using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class EsDailyFinalFlatSynchronizationTests
{
 const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
 static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Private)!.GetValue(o)!;
 static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Private)!.SetValue(o,value);
 [Fact] public async Task Close_fill_twelve_ms_after_refresh_is_flushed_before_retirement_without_next_ITI()
 {
  await using var f=await Fixture.Start();Assert.Single(f.State.Holds);Assert.Equal(1,f.State.AdmissionView.SignedPosition);
  Assert.Throws<InvalidOperationException>(()=>f.Host.ReleaseRun(f.Run,f.Permit));f.BlockCommit=true;
  var sync=f.Session.SynchronizeFlatForRetirementAsync(default);await f.CommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
  Assert.False(sync.IsCompleted);Assert.Empty(f.State.Holds);Assert.Equal(0,f.State.AdmissionView.SignedPosition);
  f.AllowCommit.TrySetResult();await sync;Assert.Equal(f.State.Revision,f.Buffer.DurableRevision);
  Assert.Equal(f.CloseTime,f.State.Exposure!.ObservedAtUtc);Assert.Contains(f.CloseOperation,f.State.Exposure.CoveredSubmissionIds);
  Assert.NotEqual(f.OpenDecision,f.CloseDecision);Assert.Equal(0,Field<long>(f.Session,"freshThrough"));
  await f.Session.DisposeAsync();Assert.True(f.Run.IsRetired);Assert.Null(f.Binding.Current);
 }
 [Theory][InlineData("position")][InlineData("incomplete")][InlineData("pending")][InlineData("foreign-owner")]
 public async Task Unconfirmed_nonflat_or_foreign_coverage_cannot_retire(string fault)
 {
  await using var f=await Fixture.Start();var good=f.Coverage;
  f.Coverage=fault switch{"position"=>good with{Account=good.Account with{Positions=[new(f.Grant.ExactContract,1,6937.75m)]}},
   "incomplete"=>good with{Account=good.Account with{Complete=false}},
   "pending"=>good with{Orders=[good.Orders[0],good.Orders[1] with{Filled=false,FilledUnits=0}]},_=>good with{OwnerEpoch=2}};
  await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.SynchronizeFlatForRetirementAsync(default));
  Assert.Single(f.State.Holds);Assert.Equal(1,f.State.AdmissionView.SignedPosition);
  Assert.Throws<InvalidOperationException>(()=>f.Host.ReleaseRun(f.Run,f.Permit));Assert.False(f.Run.IsRetired);
  f.Coverage=good;await f.Session.SynchronizeFlatForRetirementAsync(default);await f.Session.DisposeAsync();
 }
 [Fact] public async Task Busy_actor_does_not_silently_skip_terminal_sync()
 {
  await using var f=await Fixture.Start();Set(f.Host.ExecutionActor,"busy",1);
  try{Assert.Equal("ES_DAILY.FINAL_FLAT.EXECUTION_BUSY",(await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Session.SynchronizeFlatForRetirementAsync(default))).Message);Assert.Single(f.State.Holds);}
  finally{Set(f.Host.ExecutionActor,"busy",0);}await f.Session.SynchronizeFlatForRetirementAsync(default);await f.Session.DisposeAsync();
 }
 sealed class Fixture:IAsyncDisposable
 {
  public readonly Binding Binding=new();public EsDailyResidentExecutionHost Host=null!;public EsDailyExecutionSession Session=null!;
  public EsDailyExecutionActorRunState Run=null!;public EsDailyExecutionHostPermit Permit=null!;public EsDailyTradeExecutionCommandState State=null!;
  public EsDailyExecutionSourceBuffer Buffer=null!;public EsDailyExecutionGrant Grant=null!;public BrokerSubmissionRecovery Coverage=null!;
  public readonly Guid OpenDecision=Guid.NewGuid(),CloseDecision=Guid.NewGuid(),OpenOperation=Guid.NewGuid(),CloseOperation=Guid.NewGuid();
  public DateTime CloseTime=new(2025,12,23,20,45,0,DateTimeKind.Utc);public bool BlockCommit;
  public readonly TaskCompletionSource CommitEntered=new(TaskCreationOptions.RunContinuationsAsynchronously),AllowCommit=new(TaskCreationOptions.RunContinuationsAsynchronously);
  public static async Task<Fixture> Start()
  {
   var f=new Fixture();f.CloseTime=f.CloseTime.AddMilliseconds(12);var before=f.CloseTime.AddMilliseconds(-12);
   var clock=new Clock(f.CloseTime);var alias="final-flat-"+Guid.NewGuid().ToString("N");var lane=$"Emulator/{alias}/ES/Daily";
   f.Grant=new(){GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),PortfolioId=1,FundId=1,BookId=1,AccountAlias=alias,Lane=lane,
    Envelope=new(){GrossContracts=1,PositionSlots=1},GrantRevision=1,CommittedEventId=1,PolicyHash=new('a',64),MaximumConsumedIntents=100,ExactContract="ES20260320",ValidUntilUtc=before.AddHours(1)};
   var broker=Substitute.For<ITradeBroker>();broker.Environment.Returns(BrokerEnvironment.Emulator);broker.AccountAlias.Returns(alias);
   var profile=new EsDailySingleActorExecutionProfile{MaximumEvidenceAgeMilliseconds=2000,ShutdownDeadlineSeconds=3,AcknowledgmentSoftDeadlineMilliseconds=10,OwnerStallDeadlineSeconds=5,SourceOutputSlots=64,BrokerRecoveryMaximumRecords=100};
   var options=new EsDailyExecutionRuntimeOptions(true,lane,TimeSpan.FromMilliseconds(2000),TimeSpan.FromSeconds(3)){DispatchSoftDeadline=TimeSpan.FromMilliseconds(10),OwnerStallDeadline=TimeSpan.FromSeconds(5)};
   var context=Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();context.ActorId.Returns(new ActorMailboxId(ActorType.Command,EsDailyTradeExecutionCommandActor.ActorName));
   var bootstrap=new ActorSystemBootstrap();bootstrap.RequireCoordinatedStartup();bootstrap.Complete();await bootstrap.ActivateAsync(default);
   f.Host=new(context,options,bootstrap,f.Binding,NullLogger<EsDailyTradeExecutionCommandActor>.Instance);await f.Host.StartAsync(default);
   f.Session=(EsDailyExecutionSession)typeof(EsDailyExecutionSession).GetConstructors(Private).Single().Invoke([profile,f.Grant,context,bootstrap,broker,Substitute.For<ICachedSequenceIdPool>(),Substitute.For<ICachedSequenceIdPool>(),Substitute.For<ICachedSequenceIdPool>(),Substitute.For<IEsDailyPortfolioRiskEvaluator>(),NullLogger<EsDailyTradeExecutionCommandActor>.Instance,clock,f.Host]);
   f.Run=Field<EsDailyExecutionActorRunState>(f.Session,"residentRun");f.Permit=Field<EsDailyExecutionHostPermit>(f.Session,"permit");f.State=Field<EsDailyTradeExecutionCommandState>(f.Run,"State");f.Buffer=Field<EsDailyExecutionSourceBuffer>(f.Session,"buffer");
   typeof(EsDailyExecutionSession).GetProperty("OwnerEpoch")!.SetValue(f.Session,1L);
   var open=f.Order(false,1,f.OpenOperation,f.OpenDecision,401);var close=f.Order(true,-1,f.CloseOperation,f.CloseDecision,1);
   f.Coverage=new(alias,1,1,11,10,new(alias,"USD",101033,101033,true,false,1,f.CloseTime,[]){SourceSequence=11},[open,close],[],[open.Identity!,close.Identity!],[]);
   broker.ReadSubmissionCoverageAsync(1,100,Arg.Any<CancellationToken>()).Returns(_=>ValueTask.FromResult(f.Coverage));
   var hold=new EsDailyExecutionHold(f.CloseOperation,"close",new('b',64),1,1,true,-1,EsDailySubmissionDisposition.Accepted,f.CloseDecision);
   var checkpoint=new EsDailyTradeExecutionCheckpointEvent{AggregateId=EsDailyTradeExecutionCommandState.SourceStream(lane),SourceRevision=10,OwnerGeneration=f.Grant.OwnerGeneration,Grant=f.Grant,Armed=false,BrokerOwnerEpoch=1,
    Exposure=new(){SnapshotRevision=8,BrokerOwnerEpoch=1,ObservedAtUtc=before,SignedPosition=1,TradeId=1,PositionGeneration=Guid.NewGuid(),Contract=f.Grant.ExactContract,ConfirmedCash=99985.25m,CoverageComplete=true,CoveredSubmissionIds=[f.OpenOperation]},
    Holds=[hold],Consumed=new(){["close"]=new('b',64)}};
   f.Buffer.InitializeCommittedRevision(10);
   var lifetime=Field<CancellationTokenSource>(f.Session,"lifetime");
   var writer=f.Buffer.RunWriterAsync(async(events,token)=>{f.CommitEntered.TrySetResult();if(f.BlockCommit)await f.AllowCommit.Task.WaitAsync(token);},lifetime.Token);Set(f.Session,"writer",writer);var restored=f.Host.ExecutionActor.RestorePreparedHistory(checkpoint,[],10,f.Permit);Assert.True(restored.Success,restored.ErrorMessage);
   return f;
  }
  BrokerRecoveredSubmission Order(bool closing,int quantity,Guid operation,Guid decision,int order)
  {
   var id=new BrokerSubmissionIdentity(operation,1,Grant.Lane,decision,closing?"close":"open",1,1,order,1,Grant.GrantId,1);
   var limit=closing?-6959m:6937.75m;
   var req=new BrokerOrderRequest(Grant.AccountAlias,BrokerEnvironment.Emulator,order.ToString(),operation,decision,BrokerOrderShape.FuturesOutright,closing,[new(decision,Grant.ExactContract,quantity,null,null,null,50)],limit,limit,limit,.25m,CloseTime.AddSeconds(2),new('b',64),Grant.PolicyHash,0,0);
   return new(req,id,1,1,true,false);
  }
  public async ValueTask DisposeAsync()
  {
   AllowCommit.TrySetResult();if(!Run.IsRetired){Coverage=Coverage with{OwnerEpoch=1,Account=Coverage.Account with{Complete=true,Positions=[]},Orders=Coverage.Orders.Select(o=>o with{Filled=true,FilledUnits=1}).ToArray()};await Session.SynchronizeFlatForRetirementAsync(default);await Session.DisposeAsync();}await Host.DisposeAsync();
  }
 }
 sealed class Clock(DateTime now):TimeProvider{public override DateTimeOffset GetUtcNow()=>new(now);}
 sealed class Binding:IEsDailyExecutionActorRunBinding
 {
  public EsDailyExecutionActorRunState? Current;public EsDailyExecutionActorRunState RequireCurrent()=>Current??throw new InvalidOperationException("No Run");
  public void BindCurrent(EsDailyExecutionActorRunState state){if(Current is not null)throw new InvalidOperationException();Current=state;}
  public void ReleaseCurrent(EsDailyExecutionActorRunState state){Assert.Same(Current,state);Current=null;}
  public IEsDailyExecutionActorRunLease CaptureCurrent()=>throw new InvalidOperationException("No submission replay");
 }
}
