using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
 public sealed class AuditFixture:IAsyncDisposable
 {
  public readonly Guid Run=Guid.NewGuid(),Generation=Guid.NewGuid();public readonly AttemptSupervisor Owner;public readonly SnapshotFinancialClock Clock;public readonly FinancialCausalWorkRegistry Work;public readonly SnapshotFinancialDeferredWorkOwner Broker;public readonly SnapshotFinancialBrokerObservationContext Observations;
  public AuditFixture(){var p=new SupervisionProfile(new('a',64),"ControlledFrameOnly",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(Run,7);EsDailyNumber N(string s,string u)=>new(EsDailyNumericType.Int64,u,"Controlled",s);FinancialCausalWorkRegistry? work=null;Clock=new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Run,Generation,new(16,64),ct=>work!.JoinCurrentFrameChildrenAsync(ct),1001);Work=work=new(Clock,Owner,16,4,32);Work.RequireFrames();Broker=new(Clock,Owner,Owner.Profile.InFlight);Observations=new(Clock,Broker,"ControlledAccount");}
  public async ValueTask DisposeAsync(){Observations.Dispose();Broker.Dispose();await Clock.DisposeAsync();await Owner.JoinAsync();Owner.Dispose();}
 }
