using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
public class OwnedNormalWireTests
{
 static readonly DateTimeOffset At=DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");
 static string H(char c)=>new(c,64);
 static ControlAttempt Attempt()=>new(Guid.NewGuid(),3,Guid.NewGuid(),H('a'),H('b'),H('c'),1,2,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,At,At,At.AddMinutes(10),new());
 static RuntimeBindingRequest Binding(ControlAttempt a)=>new(a.RunId,a.Generation,a.SubmittedRequestSha256,new('d',32),Path.GetFullPath("test-state"),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-role","nats-role","emulator");
 [Fact]public void NormalWireDeserializesThroughFrozenActualContractAndFingerprint()
 {
  var a=Attempt();var b=Binding(a);var target=b.Validate();var wire=OwnedNormalWire.Invocation(a,b,H('e'),H('f'),new(123,456,Path.GetFullPath("host.exe"),H('a')),Path.Combine(target.MutableDirectory,target.NamespaceKey+".json"),new(2026,11,4),new(2026,11,4),50000m);
  var actual=JsonSerializer.Deserialize<BacktestingWorkerInvocation>(CanonicalJson.Serialize(wire),new JsonSerializerOptions{RespectRequiredConstructorParameters=true})!;
  Assert.Equal(a.RunId,actual.Run.Id.Value);Assert.Equal(a.Generation,actual.Run.Generation);Assert.Equal(BacktestingRunStage.Reset,actual.Run.Stage);Assert.Equal(BacktestingInputFingerprint.Compute(actual.Input),actual.Run.RequestSha256);Assert.NotEqual(a.SubmittedRequestSha256,actual.Run.RequestSha256);Assert.Equal(123,actual.Controller.ProcessId);Assert.Equal(a.StartOperationId,actual.StackOwnerToken);
  Assert.Equal(CanonicalJson.Hash(OwnedNormalWire.TargetEnvelope(b)),actual.Run.TargetRegistrySha256);
 }
 [Theory][InlineData(0)][InlineData(-1)]public void InvalidCapitalRejected(decimal capital)=>Assert.Throws<InvalidDataException>(()=>OwnedNormalWire.NormalRequestFingerprint(new(2026,11,4),new(2026,11,4),capital,H('a'),H('b')));
 [Fact]public void TargetIdentityChangesWithGeneration(){var a=Attempt();var b=Binding(a);Assert.NotEqual(CanonicalJson.Hash(OwnedNormalWire.TargetEnvelope(b)),CanonicalJson.Hash(OwnedNormalWire.TargetEnvelope(b with{Generation=4})));}
 static (JsonObject,CaseResourcePlan) Metadata()
 {
  var a=Attempt();var b=Binding(a);var p=new CaseResourcePlan(2,new(a.RunId,a.Generation,a.SubmittedRequestSha256,a.ResolvedCaseSha256,a.OwnerEpoch),b,CanonicalJson.Hash(OwnedNormalWire.TargetEnvelope(b)));
  var marker=new JsonObject{["Instance"]=b.InfrastructureInstance,["RunId"]=a.RunId,["Generation"]=a.Generation,["TargetSha256"]=p.TargetRegistrySha256};
  return(new(){["Version"]=1,["State"]="Prepared",["Owner"]=marker.ToJsonString(),["Secrets"]=new JsonObject{["pg"]=H('a'),["nats"]=H('b')},["SelectedResources"]=new JsonObject{["Scylla"]="NotSelected.FileReplay"}},p);
 }
 [Fact]public void ExactActualResourceMetadataAccepted(){var(m,p)=Metadata();OwnedNormalWorkerLaunchFactory.ValidateMetadata(m,p);}
 [Theory][InlineData("State")][InlineData("Owner")][InlineData("Secrets")][InlineData("SelectedResources")]public void MissingActualResourceProofRejected(string key){var(m,p)=Metadata();m.Remove(key);Assert.Throws<InvalidDataException>(()=>OwnedNormalWorkerLaunchFactory.ValidateMetadata(m,p));}
 [Fact]public void ForeignPreparedMarkerRejected(){var(m,p)=Metadata();var marker=JsonNode.Parse(m["Owner"]!.GetValue<string>())!;marker["Generation"]=4;m["Owner"]=marker.ToJsonString();Assert.Throws<InvalidDataException>(()=>OwnedNormalWorkerLaunchFactory.ValidateMetadata(m,p));}
 [Fact]public void InlineCredentialWrongScopeRejected(){var(m,p)=Metadata();m["Secrets"]!["scylla"]=H('c');Assert.Throws<InvalidDataException>(()=>OwnedNormalWorkerLaunchFactory.ValidateMetadata(m,p));}
}
