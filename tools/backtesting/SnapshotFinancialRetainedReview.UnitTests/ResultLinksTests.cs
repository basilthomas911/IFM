using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.FinancialRetainedReview;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class ResultLinksTests
{
 sealed class Fixture
 {
  internal readonly FinancialOwnedSubject Subject=new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"Controlled.Source","101","701","Owned","ES20261218");internal readonly Guid Token=Guid.NewGuid();internal readonly WorkerProcessIdentity Child=new(123,456,"C:/Controlled/child.exe",new('a',64)),Parent=new(234,567,"C:/Controlled/parent.exe",new('b',64));internal readonly WorkerPinnedFile Startup,After,Joined;internal readonly JsonElement Observation;internal readonly JsonObject Result;
  internal Fixture(){var root=Path.Combine(Path.GetTempPath(),"ifm-retained-link-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);WorkerPinnedFile FilePin(string name){var p=Path.Combine(root,name);File.WriteAllText(p,"Controlled readonly reviewer fixture");var b=File.ReadAllBytes(p);return new(p,b.Length,WorkerV2Files.Hash(b));}Startup=FilePin("startup.json");After=FilePin("after.json");Joined=FilePin("joined.json");Observation=JsonSerializer.SerializeToElement(new{Subject,Actual=Child},WorkerV2Files.Json);Result=JsonSerializer.SerializeToNode(new{Version=1,Contract="FinancialPretradeResult.v1",Subject.RunId,Generation=Subject.ControlGeneration,WorkerToken=Token,ActualStartupObservation=Startup,ActualFinancialReadback=After,ActualJoinedOwners=Joined},WorkerV2Files.Json)!.AsObject();}
  internal void Require(WorkerProcessIdentity? child=null,WorkerProcessIdentity? parent=null)=>FinancialRetainedResultLinks.Require(JsonSerializer.SerializeToElement(Result),Subject,Token,Startup,After,Joined,Observation,child??Child,Parent,parent??Parent);
 }
 [Fact]public void Exact_result_links_are_accepted_without_starting_owners(){new Fixture().Require();}
 [Theory][InlineData("RunId")][InlineData("WorkerToken")]public void Foreign_subject_or_worker_token_is_rejected(string field){var f=new Fixture();f.Result[field]=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>f.Require());}
 [Fact]public void Foreign_generation_is_rejected(){var f=new Fixture();f.Result["Generation"]=2;Assert.Throws<InvalidDataException>(()=>f.Require());}
 [Theory][InlineData("ActualStartupObservation")][InlineData("ActualFinancialReadback")][InlineData("ActualJoinedOwners")]public void Substituted_result_pin_is_rejected(string role){var f=new Fixture();var p=f.Result[role]!.AsObject();p["Path"]=f.Startup.Path+".foreign";Assert.Throws<InvalidDataException>(()=>f.Require());}
 [Fact]public void Changed_original_file_is_rejected(){var f=new Fixture();File.AppendAllText(f.After.Path,"tamper");Assert.Throws<InvalidDataException>(()=>f.Require());}
 [Fact]public void Startup_child_identity_must_equal_actual_os_join(){var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Require(child:f.Child with{ProcessStartedUtcTicks=457}));}
 [Fact]public void Envelope_controller_must_equal_actual_parent_identity(){var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Require(parent:f.Parent with{ProcessId=999}));}
}
