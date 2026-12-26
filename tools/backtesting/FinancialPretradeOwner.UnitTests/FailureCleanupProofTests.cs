using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.FinancialPretradeOwner;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FailureCleanupProofTests
{
 [Theory][InlineData("")][InlineData("NativeReleased")][InlineData("PhysicalReleased")][InlineData("PendingReceipts")][InlineData("RootDisposed")][InlineData("WorkerToken")]
 public void Joined_cleanup_only(string tamper){var run=Guid.NewGuid();var op=Guid.NewGuid();var token=Guid.NewGuid();var h=new string('a',64);var at=new ControlAttemptAddress(run,1,h,h,1,op);var subject=new FinancialOwnedSubject(run,1,Guid.NewGuid(),Guid.NewGuid(),"session","p","f","account","ES20261218");var child=new WorkerProcessIdentity(123456789,1,"controlled.exe",h);var id=new AttemptBudgetIdentity(op,h,DateTimeOffset.UnixEpoch,DateTimeOffset.UnixEpoch.AddMinutes(1),h,run,1);var x=JsonSerializer.SerializeToNode(new{Version=1,Contract="FinancialPretradeFailureCleanup.v1",Subject=subject,WorkerToken=token,ActualChild=child,ActualNative=(WorkerProcessIdentity?)null,NativeProcessAbsent=true,NativeReleased=true,PhysicalReleased=true,Supervision=new SupervisionSnapshot(id,"Stopped",TimeSpan.Zero,null,0,0),CausalWork=new{PendingReceipts=0,CurrentPendingCausalWork=0},ActualRoot=new{Subject=subject,RootDisposed=true,ActorStartupPresent=false,ActorLifetimeCompleted=true,MonitorStarted=false,MonitorLifetimeCompleted=true,AuditStarted=false,AuditStopped=true,AuditWriterCompleted=true,OrderObservationOwnerPresent=false,AccountObservationOwnerPresent=false,ActualNormalTransport=(object?)null,Callbacks=new{UnsettledOrders=0,UnsettledAccounts=0}},ActualFinancialReadback=new{Contract="FinancialPartialStartupCleanup.v1"}},WorkerV2Files.Json)!;switch(tamper){case "NativeReleased":case "PhysicalReleased":x[tamper]=false;break;case "PendingReceipts":x["CausalWork"]![tamper]=1;break;case "RootDisposed":x["ActualRoot"]![tamper]=false;break;case "WorkerToken":x[tamper]=Guid.NewGuid();break;}using var doc=JsonDocument.Parse(x.ToJsonString());if(tamper=="")JoinedFailureProof.Require(doc.RootElement,subject,at,token,child);else Assert.Throws<InvalidDataException>(()=>JoinedFailureProof.Require(doc.RootElement,subject,at,token,child));}
}
