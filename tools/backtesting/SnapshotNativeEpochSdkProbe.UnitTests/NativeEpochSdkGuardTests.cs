using System.Text.Json;
using Ifm.SnapshotNativeEpochSdkProbe;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public class NativeEpochSdkGuardTests {
 static NativeEpochSdkInvocation Input(){using var d=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"original-mapping-request.json")));var request=d.RootElement.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>()!;var profile=d.RootElement.GetProperty("PhysicalProfile").Deserialize<WorkerPinnedFile>()!;return new("IFM.SP12.NativeEpochSdkInvocation.v1",request,Guid.NewGuid(),profile,[profile],20,false,false,"NativeEpochSdkOnly");}
 [Fact]public void Actual_loaded_probe_owners_match_reviewed_native_and_driver_bytes()=>NativeEpochSdkGuards.RequireLoadedOwners();
 static NativeEpochSdkAdmission Admission()=>new("IFM.SP12.NativeEpochSdkAdmission.v1",true,true,new('a',64),"NativeEpochSdkOnly",false);
 [Fact]public void Explicit_distinct_worker_and_book_epochs_are_accepted_without_financial_permission(){var i=Input();NativeEpochSdkGuards.Require(i,Admission(),new('a',64));Assert.NotEqual(i.WorkerGeneration,i.Request.NativeEpoch);}
 [Theory][InlineData("same")][InlineData("worker-empty")][InlineData("book-empty")][InlineData("count")][InlineData("strategy")][InlineData("finance")][InlineData("scope")]
 public void Wrong_epoch_or_effect_scope_fails_before_process(string kind){var i=Input();i=kind switch{"same"=>i with{WorkerGeneration=i.Request.NativeEpoch},"worker-empty"=>i with{WorkerGeneration=Guid.Empty},"book-empty"=>i with{Request=i.Request with{NativeEpoch=Guid.Empty}},"count"=>i with{MaximumDecodedRecords=1710},"strategy"=>i with{StrategyEvaluationAllowed=true},"finance"=>i with{FinancialExecutionAllowed=true},_=>i with{Scope="FinancialLifecycle"}};Assert.Throws<InvalidDataException>(()=>NativeEpochSdkGuards.Require(i,Admission(),new('a',64)));}
 [Theory][InlineData("false")][InlineData("pin")][InlineData("financial")][InlineData("bootstrap")]
 public void Unadmitted_or_wrong_bound_packet_fails_before_process(string kind){var a=Admission();a=kind switch{"false"=>a with{RootAdmitted=false},"pin"=>a with{RequestSha256=new('b',64)},"financial"=>a with{FinancialExecutionPermitted=true},_=>a with{BootstrapQualified=false}};Assert.Throws<InvalidDataException>(()=>NativeEpochSdkGuards.Require(Input(),a,new('a',64)));}
}
