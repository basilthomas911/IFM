using System.Reflection;
using System.Runtime.CompilerServices;
using Ifm.SnapshotFinancialPostgres;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class FinancialPostgresTests
{
 sealed class ResourceControl(Guid run):IFinancialOwnedWorkerControl,IDisposable
 {
  public Guid RunId{get;set;}=run;public long Generation{get;set;}=1;public bool AdmissionClosed{get;set;}public bool BusinessAdmissionEstablished=>false;public bool Disposed;public Exception? EpochFailure;public FinancialOwnedInvocationEnvelope? Envelope;public int Checks;
  public CancellationToken StopAdmission=>default;public CancellationToken StartupCancellation=>default;public WorkerV2FinalCut? LastCut=>null;
  public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken token){ObjectDisposedException.ThrowIf(Disposed,this);token.ThrowIfCancellationRequested();Checks++;if(EpochFailure is{} failure)throw failure;if(AdmissionClosed&&effect is not(WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown))throw new OperationCanceledException();return ValueTask.CompletedTask;}
  public void RequireOriginalEnvelope(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p){ObjectDisposedException.ThrowIf(Disposed,this);if(!ReferenceEquals(e,Envelope))throw new InvalidDataException("ControlledOriginalEnvelopeMismatch");}
  public void RequireStartupQualification(SnapshotRuntimeProfileBinding p)=>ObjectDisposedException.ThrowIf(Disposed,this);public void BindActualPreparedOwners(FinancialPreparedOwners p)=>throw new NotSupportedException();public Task WaitForInitialStartAsync(CancellationToken t)=>throw new NotSupportedException();public ValueTask StopControlObservationAsync(CancellationToken t)=>throw new NotSupportedException();public void BeginAdmittedFrame()=>throw new NotSupportedException();public void ObserveQuiescentBoundary(WorkerV2FinalCut cut)=>throw new NotSupportedException();public void Dispose()=>Disposed=true;
 }
 static void Field(object o,string name,object value)=>o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(o,value);
 [Fact]public async Task Actual_resource_guard_survives_disposed_captured_clock_frame_while_SQL_remains_strict()
 {
  var run=Guid.NewGuid();var generation=Guid.NewGuid();var time=new ManualPhysicalTime();var p=Profile();using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),time.GetUtcNow(),p,time).BindRun(run,1),_=>{},time);using var control=new ResourceControl(run);using var binding=WorkerEpochProtocolScope.Install(control);
  EsDailyNumber N(long n,string unit="ns")=>new(EsDailyNumericType.Int64,unit,"Controlled.v1",n.ToString());var mapping=new EsDailyClockMapping("Controlled.Identity.v1","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N(0),N(0),N(1,"ratio"),N(1,"ratio"));await using var clock=new SnapshotFinancialClock(mapping,run,generation,new(4,4),_=>ValueTask.CompletedTask);
  var gate=new FinancialPostgresWorkGate(owner,control,clock);var pg=(FinancialEstablishedPostgres)RuntimeHelpers.GetUninitializedObject(typeof(FinancialEstablishedPostgres));Field(pg,"gate",gate);
  var envelope=new FinancialOwnedInvocationEnvelope(1,"Controlled.NoFinancialAuthority",false,null!,new(run,1,generation,Guid.NewGuid(),"Controlled","101","701","ControlledAccount","ES20261218"),null!,null!,null!,null!,null!,null!);control.Envelope=envelope;
  var root=(FinancialRootFacade)RuntimeHelpers.GetUninitializedObject(typeof(FinancialRootFacade));Field(root,"invocation",envelope);Field(root,"owner",owner);Field(root,"establishedPostgres",pg);
  var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Task continuation;
  using(clock.EnterReplayFrame(run,generation,Guid.NewGuid()))continuation=Task.Run(async()=>
  {
   await release.Task;Assert.Equal("SNAPSHOT.FINANCIAL_CLOCK.FRAME_EXPIRED",Assert.Throws<InvalidOperationException>(()=>clock.ReplayFrameId).Message);
   await root.RequireActualResourceAccessAsync(default);Assert.True(control.Checks>0);Assert.False(gate.IsOriginalAmbientPretradeCleanupScope);
   var called=false;Assert.Equal("SNAPSHOT.FINANCIAL_CLOCK.FRAME_EXPIRED",(await Assert.ThrowsAsync<InvalidOperationException>(()=>gate.ExecuteAsync(_=>{called=true;return Task.FromResult(1);},default))).Message);Assert.False(called);
   Assert.Equal("SNAPSHOT.FINANCIAL_CLOCK.FRAME_EXPIRED",Assert.Throws<InvalidOperationException>(()=>gate.IsOriginalPretradeCleanupScope).Message);
   control.EpochFailure=new InvalidDataException("ControlledStaleEpoch");Assert.Equal("ControlledStaleEpoch",(await Assert.ThrowsAsync<InvalidDataException>(()=>root.RequireActualResourceAccessAsync(default).AsTask())).Message);control.EpochFailure=null;
   control.RunId=Guid.NewGuid();await Assert.ThrowsAsync<InvalidDataException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());control.RunId=run;
   control.Generation=2;await Assert.ThrowsAsync<InvalidDataException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());control.Generation=1;
   var global=typeof(WorkerEpochProtocolScope).GetField("current",BindingFlags.Static|BindingFlags.NonPublic)!;using(var foreign=new ResourceControl(run){Envelope=envelope}){global.SetValue(null,foreign);try{await Assert.ThrowsAsync<InvalidDataException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());}finally{global.SetValue(null,control);}}
   control.AdmissionClosed=true;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());control.AdmissionClosed=false;
   owner.SealAdmission("ControlledSeal");await Assert.ThrowsAsync<SupervisionException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());
   Assert.Equal(7,await gate.RunUnadmittedCleanupAsync(async ct=>
   {
    Assert.True(gate.IsOriginalAmbientPretradeCleanupScope);await root.RequireActualResourceAccessAsync(ct);
    Task independent;using(ExecutionContext.SuppressFlow())independent=Task.Run(async()=>{Assert.False(gate.IsOriginalAmbientPretradeCleanupScope);await Assert.ThrowsAsync<SupervisionException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());});await independent;return 7;
   },owner.CleanupToken));
   control.Disposed=true;await Assert.ThrowsAsync<ObjectDisposedException>(()=>root.RequireActualResourceAccessAsync(default).AsTask());
  });release.SetResult();await continuation;gate.DisposeAfterJoin();
 }
 [Fact]public async Task Expired_inherited_cleanup_permit_cannot_become_resource_cleanup_authority()
 {
  using var f=new Fixture();f.Control.BusinessAdmissionEstablished=false;f.Seal();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Task? inherited=null;
  await f.Gate.RunUnadmittedCleanupAsync(_=>{inherited=Task.Run(async()=>{await release.Task;Assert.Equal("FINANCIAL.DB.ORIGINAL_WORK_NOT_ACTIVE",Assert.Throws<InvalidOperationException>(()=>f.Gate.IsOriginalAmbientPretradeCleanupScope).Message);});return Task.FromResult(1);},f.Owner.CleanupToken);
  release.SetResult();await inherited!;Assert.False(f.Gate.IsOriginalAmbientPretradeCleanupScope);f.Gate.DisposeAfterJoin();
 }
}
