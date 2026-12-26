using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.FinancialPretradeController;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class PretradeSourceProgressTests
{
 sealed class Fixture
 {
  public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-source-progress-"+Guid.NewGuid().ToString("N"));public readonly Guid Run=Guid.Parse("58b87efe-5afd-4af3-88e0-24f7157e3b47"),Worker=Guid.NewGuid();public readonly WorkerProcessIdentity Actual=WorkerV2Files.CurrentProcess();
  public PretradeSourceProgress Value(int ordinal,Action<JsonObject>? mutate=null)
  {
   var json=JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"fixtures","source"+ordinal+".json")))!.AsObject();mutate?.Invoke(json);var frame=json["ActualFrameId"]!.GetValue<Guid>();var path=Path.Combine(Root,"aggregate-publications","actual-completed-source-frame-"+frame.ToString("N")+".json");Directory.CreateDirectory(Path.GetDirectoryName(path)!);var bytes=JsonSerializer.SerializeToUtf8Bytes(json,WorkerV2Files.Json);File.WriteAllBytes(path,bytes);
   var ack=json["ActualNativeAcknowledgement"]!;var ns=ack["AvailableNs"]!.GetValue<long>();var cut=new WorkerV2FinalCut(DateTimeOffset.UnixEpoch.AddTicks(ns/100+(ns%100==0?0:1)),ordinal+1,"ES.MBP10",ordinal,(ulong)ordinal,"PreparedNativeInput",[new("ES.MBP10",ordinal)]);
   return new(1,new(1,Run,1,Worker,1,ordinal+1,AttemptSupervisor.FixturePreparationPhase,cut),frame,Actual,new(path,bytes.Length,WorkerV2Files.Hash(bytes)),true);
  }
  public void Require(PretradeSourceProgress value)=>PretradeSourceProgressRules.Require(value,Run,1,Worker,1,Actual,Root);
  public ControlAttempt Attempt()=>new(Run,1,Guid.NewGuid(),new('a',64),new('b',64),new('c',64),1,1,ControlPhase.Running,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.Running,ControlEvidenceState.Incomplete,DateTimeOffset.UnixEpoch,DateTimeOffset.UnixEpoch,DateTimeOffset.UnixEpoch.AddTicks(1),new(),new(Worker,Actual.ProcessId,new DateTimeOffset(Actual.ProcessStartedUtcTicks,TimeSpan.Zero),new('d',64),"CaseWorkerEpochFence.v2"));
 }
 static SupervisionProfile Profile(){var b=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"resources.json"));return SupervisionProfile.Read(b,WorkerV2Files.Hash(b));}
 [Fact]public void Actual_completed_v12_source_receipts_refresh_only_monotonic_completed_work_not_duplicate_or_idle()
 {
  var f=new Fixture();var a=f.Value(1);var b=f.Value(2);f.Require(a);f.Require(b);var gate=new WorkerProgressGate();var time=new ManualPhysicalTime();var p=Profile();using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),time.GetUtcNow(),p,time),_=>{},time);owner.EnterFixturePreparationPhase();var deadline=owner.Identity.HardDeadlineUtc;
  Assert.True(gate.Observe(a.Progress,f.Attempt(),1));owner.ObserveProgress("AuthenticatedCompletedSource",a.Progress.Revision);time.Advance(TimeSpan.FromSeconds(179));Assert.True(gate.Observe(b.Progress,f.Attempt(),1));owner.ObserveProgress("AuthenticatedCompletedSource",b.Progress.Revision);time.Advance(TimeSpan.FromSeconds(179));Assert.False(gate.Observe(b.Progress,f.Attempt(),1));time.Advance(TimeSpan.FromSeconds(1));Assert.Equal("SUPERVISION.NO_PROGRESS_TIMEOUT",owner.Snapshot().Failure!.Code);Assert.Equal(deadline,owner.Identity.HardDeadlineUtc);
 }
 [Theory][InlineData("unacked")][InlineData("unreleased")][InlineData("drainedV2")][InlineData("sourceOrdinal")][InlineData("ackSequence")][InlineData("sourceFrame")][InlineData("missingPublishedFrame")][InlineData("causalNotComplete")][InlineData("foreignRun")][InlineData("foreignWorker")][InlineData("foreignEpoch")][InlineData("foreignProcess")][InlineData("frameSequence")][InlineData("phase")][InlineData("wrongPath")]
 public void Failed_drained_unacknowledged_foreign_or_uncompleted_source_cannot_refresh_original_owner(string fault)
 {
  var f=new Fixture();var value=f.Value(1,j=>
  {
   if(fault=="unacked")j["InputAcknowledgementObserved"]=false;if(fault=="unreleased")j["OriginalFrameLeaseReleased"]=false;if(fault=="drainedV2")j["Version"]=2;
   if(fault=="sourceOrdinal")j["OriginalRawOrdinal"]=99;if(fault=="ackSequence")j["ActualNativeAcknowledgement"]!["ActualApplySequence"]=99;
   if(fault=="sourceFrame")j["ActualNativeAcknowledgement"]!["ActualSourceReplayFrameId"]=Guid.NewGuid();if(fault=="missingPublishedFrame"){j["SourceFrameIdDeclared"]=false;j["ActualJournalSourceCommands"]=1;j["ActualNativeAcknowledgement"]!["ActualSourceReplayFrameId"]=null;}
  });
  value=fault switch{"causalNotComplete"=>value with{CausalFrameCompleted=false},"foreignRun"=>value with{Progress=value.Progress with{RunId=Guid.NewGuid()}},"foreignWorker"=>value with{Progress=value.Progress with{WorkerToken=Guid.NewGuid()}},"foreignEpoch"=>value with{Progress=value.Progress with{ControllerEpoch=2}},"foreignProcess"=>value with{Actual=value.Actual with{ProcessId=value.Actual.ProcessId+1}},"frameSequence"=>value with{Progress=value.Progress with{Revision=3,Cut=value.Progress.Cut! with{FrameSequence=3}}},"phase"=>value with{Progress=value.Progress with{Phase="Heartbeat"}},"wrongPath"=>value with{CompletedSourceFrame=value.CompletedSourceFrame with{Path=Path.Combine(f.Root,"elsewhere.json")}},_=>value};
  var time=new ManualPhysicalTime();var p=Profile();using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),time.GetUtcNow(),p,time),_=>{},time);owner.EnterFixturePreparationPhase();var before=owner.Snapshot().ProgressRevision;Assert.ThrowsAny<Exception>(()=>{f.Require(value);owner.ObserveProgress("AuthenticatedCompletedSource",value.Progress.Revision);});Assert.Equal(before,owner.Snapshot().ProgressRevision);time.Advance(TimeSpan.FromSeconds(180));Assert.Equal("SUPERVISION.NO_PROGRESS_TIMEOUT",owner.Snapshot().Failure!.Code);
 }
}
