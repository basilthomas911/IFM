using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FinancialCommandIdentityTests
{
 internal static (FinancialOwnedInvocationEnvelope Envelope,WorkerV2Command Command) Data()
 {
  var run=Guid.NewGuid();var controller=Guid.NewGuid();var h=new string('a',64);var pin=new WorkerPinnedFile("C:/component-not-opened",1,h);var subject=new WorkerControllerFenceSubject(run,1,Guid.NewGuid(),h,h,"C:/component-control-not-opened",h,h);
  var worker=new SnapshotWorkerInvocation(1,"CaseSnapshotWorker.v1",subject,controller,1,Guid.NewGuid(),new(1,1,"C:/component-not-started.exe",h),EsDailyProfile.ApplicationLifecycle,pin,pin,pin,pin,pin,pin,pin,pin,pin,"C:/component-owned","C:/component-owned/protocol");
  var scope=new FinancialOwnedSubject(run,1,Guid.NewGuid(),Guid.NewGuid(),"SyntheticControlled.Session","P","F","A","ES20261218");var envelope=new FinancialOwnedInvocationEnvelope(1,"FinancialOwnedInvocation.v1",false,worker,scope,pin,pin,pin,pin,pin,pin);return(envelope,new(2,run,1,controller,1,Guid.NewGuid(),WorkerV2CommandKind.Inspect,h,h,h));
 }
 [Fact]public void ExactTypedInspectionHeaderIsOnlyDataValidation(){var(e,c)=Data();FinancialWorkerCommandRules.Validate(e,c);Assert.False(e.RootAdmitted);}
 [Theory][InlineData("Run")][InlineData("Generation")][InlineData("Controller")][InlineData("Epoch")][InlineData("Operation")][InlineData("Submitted")][InlineData("Case")][InlineData("Capability")][InlineData("Version")][InlineData("Kind")]
 public void ForeignOrUnknownCommandRejectsBeforeAnyControlIo(string field)
 {
  var(e,c)=Data();var changed=field switch{"Run"=>c with{RunId=Guid.NewGuid()},"Generation"=>c with{Generation=2},"Controller"=>c with{ControllerId=Guid.NewGuid()},"Epoch"=>c with{ControllerEpoch=2},"Operation"=>c with{OperationId=Guid.Empty},"Submitted"=>c with{SubmittedRequestSha256=new('b',64)},"Case"=>c with{ResolvedCaseSha256=new('c',64)},"Capability"=>c with{CapabilitySha256=new('d',64)},"Version"=>c with{Version=3},"Kind"=>c with{Kind=(WorkerV2CommandKind)999},_=>throw new Exception()};Assert.Throws<InvalidDataException>(()=>FinancialWorkerCommandRules.Validate(e,changed));
 }
}
