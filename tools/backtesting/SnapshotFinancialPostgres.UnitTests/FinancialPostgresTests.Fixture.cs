using Ifm.SnapshotFinancialPostgres;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.Time;
[assembly:CollectionBehavior(DisableTestParallelization=true)]

public sealed partial class FinancialPostgresTests
{
 static SupervisionProfile Profile()=>new(new string('a',64),"Controlled.EstablishedDb.v1",240,60,30,120,5,120,40,10,64,4194304,64,4294967296,4,10737418240,5368709120,1073741824,134217728,128,4194304,100,new(1,1,100,1000,1,1,100,100,10000,1000),64,64);
 sealed class Clock(Guid run):TimeProvider,IMessageFrameClockIdentity
 {
  public Guid? RunId{get;set;}=run;public Guid? Generation{get;set;}=Guid.NewGuid();public Guid? ReplayFrameId{get;set;}=Guid.NewGuid();
  public string ClockDomainId=>"Controlled.FinancialBusiness";
  public override DateTimeOffset GetUtcNow()=>new(2026,11,4,14,33,0,TimeSpan.Zero);
  public IDisposable EnterReplayFrame(Guid r,Guid g,Guid f)=>throw new NotSupportedException("Controlled identity only");
 }
 sealed class Control(Guid run):IWorkerEpochProtocol,IDisposable
 {
  readonly CancellationTokenSource stopped=new();
  public Guid RunId=>run;public long Generation=>1;public bool AdmissionClosed{get;private set;}public bool BusinessAdmissionEstablished{get;set;}=true;
  public CancellationToken StopAdmission=>stopped.Token;public CancellationToken StartupCancellation=>stopped.Token;public WorkerV2FinalCut? LastCut=>null;
  public void Seal(){AdmissionClosed=true;stopped.Cancel();}
  public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken token)
  {token.ThrowIfCancellationRequested();if(AdmissionClosed&&effect is not(WorkerEpochEffect.ReadSource or WorkerEpochEffect.AdvanceClock or WorkerEpochEffect.DispatchEstablished or WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown))throw new OperationCanceledException(stopped.Token);return ValueTask.CompletedTask;}
  public void BeginAdmittedFrame()=>RequireAsync(WorkerEpochEffect.AdmitFrame,default).GetAwaiter().GetResult();
  public void ObserveQuiescentBoundary(WorkerV2FinalCut cut)=>throw new NotSupportedException("No actual business frame claim");
  public void Dispose()=>stopped.Dispose();
 }
 sealed class Fixture:IDisposable
 {
  public readonly Guid Run=Guid.NewGuid();public readonly ManualPhysicalTime Time=new();public readonly Control Control;public readonly Clock Clock;
  public readonly AttemptSupervisor Owner;public readonly FinancialPostgresWorkGate Gate;readonly IDisposable binding;readonly List<TaskCompletionSource> lifetimes=[];
  public Fixture(SupervisionProfile? profile=null){Control=new(Run);Clock=new(Run);var p=profile??Profile();Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('b',64),Time.GetUtcNow(),p,Time).BindRun(Run,1),_=>Control.Seal(),Time);binding=WorkerEpochProtocolScope.Install(Control);Gate=new(Owner,Control,Clock);}
  public TaskCompletionSource Lifetime(){var task=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);lifetimes.Add(task);return task;}
  public async Task<FinancialPostgresWorkPermit> Permit(WorkerEpochEffect effect=WorkerEpochEffect.DispatchEstablished)=>await Gate.RegisterAsync(Guid.NewGuid(),Lifetime().Task,effect,default);
  public void Seal(){Control.Seal();Owner.SealAdmission("Controlled.EntrySeal");}
  public void Dispose(){foreach(var t in lifetimes)t.TrySetResult();binding.Dispose();Owner.Dispose();Control.Dispose();}
 }
 sealed class Raw:IPostgresEventTransaction
 {
  public int Calls;public readonly List<string> Modes=[];
  Task<T> Run<T>(string mode,Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token)
  {Interlocked.Increment(ref Calls);lock(Modes)Modes.Add(mode);return work(null!,token);}
  public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)=>Run("Once",work,token);
  public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)=>Run("RetryOnConfirmedRollback",work,token);
  public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)=>Run("ReadOnly",work,token);
 }
}
