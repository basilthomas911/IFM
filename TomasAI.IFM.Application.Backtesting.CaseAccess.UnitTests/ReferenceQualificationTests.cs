using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class ReferenceQualificationTests
{
 [Fact]public void Reviewed_exact_artifacts_return_component_only_typed_proof()
 {var f=new Fixture();var proof=f.Verify();Assert.Equal("SourceAndComponentQualified",proof.Scope);Assert.False(proof.NormalStartupProven);Assert.False(proof.FinancialLifecycleProven);Assert.False(proof.TradingAuthorized);Assert.Throws<CaseAccessException>(()=>proof.RequireSelection(new string('f',64),f.Case,f.Resolved));}
 [Theory][InlineData("MissingPlane")][InlineData("UnknownPlane")][InlineData("MissingReceiptKind")][InlineData("ForeignReference")][InlineData("OldCore")][InlineData("CorruptEvidence")][InlineData("CompleteBoolean")][InlineData("FailedTrx")][InlineData("HistoryOldCore")][InlineData("MaterializationOtherCase")][InlineData("MissingReview")][InlineData("CoreOnlyPlane")][InlineData("NullComponent")][InlineData("CorruptNestedNats")]
 public void Invalid_or_foreign_receipts_cannot_authorize_normal_di(string mode)
 {
  var f=new Fixture();
  switch(mode)
  {
   case "MissingPlane":f.Document["Planes"]!.AsArray().RemoveAt(0);break;
   case "UnknownPlane":f.Document["Planes"]![0]!["Id"]="UnregisteredPlane";break;
   case "MissingReceiptKind":f.Document["Components"]!.AsArray().RemoveAt(0);break;
   case "ForeignReference":f.Document["ReferenceSha256"]=new string('e',64);break;
   case "OldCore":f.Document["Assemblies"]![0]!["File"]!["Sha256"]=new string('0',64);break;
   case "CorruptEvidence":f.Data[f.Document["Components"]![0]!["OriginalEvidence"]!["Path"]!.GetValue<string>()]=[1,2,3];break;
   case "CompleteBoolean":f.Document["Complete"]=true;break;
   case "FailedTrx":f.ChangeComponent("FinancialEmulator",b=>Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("failed=\"0\"","failed=\"1\"")));break;
   case "HistoryOldCore":f.ChangeComponent("History",b=>{var d=JsonNode.Parse(b)!;d["CoreSha256"]=new string('0',64);return JsonSerializer.SerializeToUtf8Bytes(d);});break;
   case "MaterializationOtherCase":f.ChangeComponent("Materialization",b=>{var d=JsonNode.Parse(b)!;d["CaseSha256"]=new string('e',64);return JsonSerializer.SerializeToUtf8Bytes(d);});break;
   case "CoreOnlyPlane":f.Document["Planes"]![0]!["AssemblyNames"]=new JsonArray("TomasAI.IFM.Application.Api.Server.Core");break;
   case "NullComponent":f.Document["Components"]![0]=null;break;
   case "CorruptNestedNats":var component=f.Document["Components"]!.AsArray().Single(c=>c!["Kind"]!.GetValue<string>()=="NatsSocket")!;var composite=JsonNode.Parse(f.Data[component["OriginalEvidence"]!["Path"]!.GetValue<string>()])!;f.Data[composite["Positive"]!["Path"]!.GetValue<string>()]=[1,2,3];break;
   case "MissingReview":f.Data.Remove(f.Document["IndependentReview"]!["Path"]!.GetValue<string>());break;
  }
  Assert.Throws<CaseAccessException>(()=>f.Verify());
 }
 [Fact]public void Untrusted_artifact_hash_is_rejected_before_reading_any_dependent_artifact()
 {var f=new Fixture();var bytes=JsonSerializer.SerializeToUtf8Bytes(f.Document);var reads=0;Assert.Throws<CaseAccessException>(()=>CaseAccessReferenceQualification.Verify(bytes,f.Selection with{TrustedQualificationSha256=new string('0',64)},p=>{reads++;return f.Data[p.Path];}));Assert.Equal(0,reads);}
 sealed class Fixture
 {
  public string Reference=new('a',64),Case=new('b',64),Resolved=new('c',64);public JsonObject Document;public QualificationSelection Selection;
  public readonly Dictionary<string,byte[]> Data=new(StringComparer.OrdinalIgnoreCase);readonly string root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"qualification-codec-fixture"));
  QualificationPin Pin(string name,byte[] bytes){var p=Path.Combine(root,name);Data[p]=bytes;return new(p,bytes.LongLength,Hash(bytes));}
  public Fixture()
  {
   var repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../"));
   var core=Pin("Core.dll",File.ReadAllBytes(Path.Combine(repo,"TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0/TomasAI.IFM.Application.Api.Server.Core.dll")));
   var access=Pin("Access.dll",File.ReadAllBytes(typeof(CaseAccessReferenceQualification).Assembly.Location));
   var all=new List<QualificationAssembly>{new("TomasAI.IFM.Application.Api.Server.Core",core),new("TomasAI.IFM.Application.Backtesting.CaseAccess",access)};
   foreach(var name in CaseAccessReferenceQualification.RequiredAssemblyNames.Where(n=>all.All(a=>a.Name!=n)))
   {
    var folder=name switch{
     "TomasAI.IFM.Framework.Storage"=>".artifacts/w04/reference-overlay/Storage/net11.0",
     "TomasAI.IFM.Framework.Messaging.Nats"=>".artifacts/w04/reference-overlay/Messaging/net11.0",
     "TomasAI.IFM.Application.Storage"=>".artifacts/w04/reference-overlay/ApplicationStorage/net11.0",
     "TomasAI.IFM.Application.Backtesting"=>".artifacts/w13/overlay/TomasAI.IFM.Application.Backtesting.EpochOverlay/net11.0",
     "TomasAI.IFM.Application.Backtesting.RunHostV2"=>".artifacts/w13/overlay/TomasAI.IFM.Application.Backtesting.RunHostV2/net11.0",
     "TomasAI.IFM.Application.Backtesting.Worker"=>"TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/Worker/bin/Debug/net11.0",
     "TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator"=>"TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/Emulator/bin/Debug/net11.0",
     "TomasAI.IFM.Application.MarketData.Rust"=>"TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/ManagedNative/bin/Debug/net11.0",
     "TomasAI.IFM.Application.Backtesting.Control"=>"TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/NativeControl/bin/Debug/net11.0",
     _=>name+"/bin/Debug/net11.0"};
    all.Add(new(name,Pin(name+".dll",File.ReadAllBytes(Path.Combine(repo,folder,name+".dll")))));
   }
   var assemblies=all.ToArray();
   var source=Pin("fixture.cs",Encoding.UTF8.GetBytes("// Synthetic codec-only fixture; never a real reference promotion."));
   var checks=new[]{"ActualPGAndAuthenticatedNatsProvisioned","ActualForeignDatabaseConnectionRejected","ActualDatabaseArchiveDecodeAndAuthorityRetired","SecondFreshNamespaceOnExactOwnedInfrastructure","OwnedWindowsNatsGracefullyJoined","ActualSdkConnectionAndServerIdentity","DurableBrokerAcknowledgementWithBinaryPayloadSkip","ActualConsumerPayloadUnchangedAndAcknowledged","ActualSdkForeignSubjectDeniedAtSocketBeforeCompleteFrame","BrokerObserverReceivedNoForbiddenFrame","Guarded.TelemetryFalse.SyncCommitAndAsyncRollback","Guarded.TelemetryTrue.SyncCommitAndAsyncRollback","CommitAfterSealRejectedBeforeSqlCommit","OwnedRollbackAndDisposalAfterSealCompleted"};
   var components=CaseAccessReferenceQualification.RequiredReceiptKinds.Select(kind=>
   {
    var json=JsonSerializer.SerializeToUtf8Bytes(new{Status="Passed",Scope="SyntheticCodecFixtureOnly_NotActualQualification",Checks=checks,CoreSha256=core.Sha256,CacheBytesUnchanged=true,CaseSha256=Case,EveryOriginalByteHashMatched=true,WorkerAdminRights=false,ActualInputFiles=1,PlannedInputFiles=1,NativeRightsExercised=1,ImmutableWritesDenied=1,Attempts=new[]{new{FreshImportScope=Guid.NewGuid(),Usage=new{HistoricalCalculations=0,CacheHits=1,ExpectedSessions=1,OriginalFilesVerified=true}},new{FreshImportScope=Guid.NewGuid(),Usage=new{HistoricalCalculations=0,CacheHits=1,ExpectedSessions=1,OriginalFilesVerified=true}}},NormalApplicationStarted=false,FinancialLifecycleExecuted=false});
    var trx=Encoding.UTF8.GetBytes("<TestRun><Results><UnitTestResult outcome=\"Passed\"/></Results><ResultSummary><Counters total=\"1\" passed=\"1\" failed=\"0\" notExecuted=\"0\"/></ResultSummary></TestRun>");
    if(kind=="NatsSocket")
    {
     QualificationPin Raw(string scenario)
     {
      var specific=scenario switch{"positive"=>new[]{"ActualPartialHeaderAndReturnedByteCountsPreserved","ActualSdkReconnectAfterAuthorisedServerKickUsesPinnedFactory","PositiveSdkLifecycleHasNoGuardFault"},"info"=>new[]{"ActualInfoServerMismatchRejectedBeforeCredentials"},"subject"=>new[]{"ActualSdkForeignSubjectRejected"},"fragment"=>new[]{"FragmentedUndeclaredHeaderDeniedBeforeCompletingBrokerFrame"},_=>new[]{"ForeignReconnectEndpointRejectedBeforeTcp"}};
      return Pin("nats-"+scenario+".json",JsonSerializer.SerializeToUtf8Bytes(new{Status="Passed",Scenario=scenario,ExpectedFatalViolation=scenario!="positive",GracefulInfrastructureJoin=true,NormalApplicationStarted=false,FinancialLifecycleExecuted=false,FixtureObserverNotApplication=true,Access=new{Faulted=scenario!="positive"},Checks=checks.Concat(specific).Concat(new[]{"ActualJetStreamOwnedStream","ActualViolationIrreversiblyLatchesCaseFailure","IndependentBrokerObserverReceivedNoForbiddenFrame"}).ToArray()}));
     }
     var composite=new QualificationNatsComposite("IFM.Backtesting.NatsSocketQualification.v1",1,"SourceAndComponentQualified","Passed",Raw("positive"),new[]{"info","subject","fragment","endpoint"}.Select(n=>new QualificationNatsNegative(n,Raw(n))).ToArray());
     return new QualificationComponent(kind,kind,"NatsSocketComposite",Pin(kind+".json",JsonSerializer.SerializeToUtf8Bytes(composite)),[source],assemblies.Select(a=>a.Name).ToArray());
    }
    var isJson=kind is "PgResources" or "NatsSocket" or "Transactions" or "History" or "Materialization";
    return new QualificationComponent(kind,kind,isJson?"JsonPassed":"Trx",Pin(kind+(isJson?".json":".trx"),isJson?json:trx),[source],assemblies.Select(a=>a.Name).ToArray());
   }).ToArray();
   var review=Pin("review.json",JsonSerializer.SerializeToUtf8Bytes(new QualificationReview("IFM.Backtesting.AccessEffectIndependentReview.v1",1,"SourceAndComponentQualified","Accepted",Reference,Case,Resolved,CaseAccessReferenceQualification.RequiredPlanes.ToArray(),assemblies,components.Select(c=>c.OriginalEvidence.Sha256).ToArray())));
   var document=new QualificationDocument("IFM.Backtesting.AccessEffectQualification.v1",1,"SourceAndComponentQualified","DailyFutures.v1",true,Reference,Case,Resolved,assemblies,CaseAccessReferenceQualification.RequiredPlanes.Select(id=>new QualificationPlane(id,assemblies.Select(a=>a.Name).ToArray(),components.Select(c=>c.Id).ToArray())).ToArray(),components,review);
   Document=JsonSerializer.SerializeToNode(document)!.AsObject();Selection=new(Hash(JsonSerializer.SerializeToUtf8Bytes(Document)),Reference,Case,Resolved,assemblies);
  }
  public void ChangeComponent(string kind,Func<byte[],byte[]> change){var component=Document["Components"]!.AsArray().Single(n=>n!["Kind"]!.GetValue<string>()==kind)!;var path=component["OriginalEvidence"]!["Path"]!.GetValue<string>();var bytes=change(Data[path]);Data[path]=bytes;component["OriginalEvidence"]!["Bytes"]=bytes.LongLength;component["OriginalEvidence"]!["Sha256"]=Hash(bytes);}
  public CaseAccessReferenceProof Verify(){var bytes=JsonSerializer.SerializeToUtf8Bytes(Document);return CaseAccessReferenceQualification.Verify(bytes,Selection with{TrustedQualificationSha256=Hash(bytes)},p=>Data[p.Path]);}
 }
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
}
