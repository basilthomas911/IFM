using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

public sealed record QualificationPin(string Path,long Bytes,string Sha256);
public sealed record QualificationAssembly(string Name,QualificationPin File);
public sealed record QualificationSelection(string TrustedQualificationSha256,string ReferenceSha256,string CaseSha256,string QualifiedResolvedSha256,QualificationAssembly[] ExpectedAssemblies);
public sealed record QualificationComponent(string Id,string Kind,string Format,QualificationPin OriginalEvidence,QualificationPin[] SourcePins,string[] AssemblyNames);
public sealed record QualificationPlane(string Id,string[] AssemblyNames,string[] ComponentIds);
public sealed record QualificationReview(string Schema,int Version,string Scope,string Decision,string ReferenceSha256,string CaseSha256,string QualifiedResolvedSha256,string[] Planes,QualificationAssembly[] Assemblies,string[] ComponentEvidenceSha256s);
public sealed record QualificationDocument(string Schema,int Version,string Scope,string Workload,bool OptionsExcluded,string ReferenceSha256,string CaseSha256,string QualifiedResolvedSha256,QualificationAssembly[] Assemblies,QualificationPlane[] Planes,QualificationComponent[] Components,QualificationPin IndependentReview);
public sealed record QualificationNatsNegative(string Scenario,QualificationPin Evidence);
public sealed record QualificationNatsComposite(string Schema,int Version,string Scope,string Status,QualificationPin Positive,QualificationNatsNegative[] Negatives);

/// <summary>Produced only by verified selected artifacts. This does not prove normal startup, a financial lifecycle or permission to trade.</summary>
public sealed class CaseAccessReferenceProof
{
 internal CaseAccessReferenceProof(QualificationSelection s){QualificationSha256=s.TrustedQualificationSha256;ReferenceSha256=s.ReferenceSha256;CaseSha256=s.CaseSha256;QualifiedResolvedSha256=s.QualifiedResolvedSha256;}
 public string QualificationSha256{get;}public string ReferenceSha256{get;}public string CaseSha256{get;}public string QualifiedResolvedSha256{get;}
 public string Scope=>"SourceAndComponentQualified";
 public bool NormalStartupProven=>false;public bool FinancialLifecycleProven=>false;public bool TradingAuthorized=>false;
 public void RequireSelection(string reference,string @case,string resolved)
 {if(reference!=ReferenceSha256||@case!=CaseSha256||resolved!=QualifiedResolvedSha256)throw new CaseAccessException("ACCESS.REFERENCE.PROOF_SELECTION");}
}

/// <summary>Closed qualification codec. The trusted artifact hash and selected assembly pins come from the backend's authenticated package selection.</summary>
public static class CaseAccessReferenceQualification
{
 public static IReadOnlyList<string> RequiredPlanes {get;}=Array.AsReadOnly(new[]{"PostgresConnectionAndCommands","NatsConnectionAndWire","CoreFilesAndJobs","HarnessSourcesAndOutputs","EmulatorCheckpointAndDurability","NativeLibraryAndArchiveOwnership","RecordedClosingQuoteProvider","NormalInvocationAndMaterialization","OwnedResourceProvisioningAndRetirement"});
 public static IReadOnlyList<string> RequiredReceiptKinds {get;}=Array.AsReadOnly(new[]{"PgResources","NatsSocket","Transactions","History","Materialization","FinancialEmulator","SourceAndFileGuards","NormalInvocation"});
 static readonly Dictionary<string,string[]> Owners=new(StringComparer.Ordinal)
 {
  ["PostgresConnectionAndCommands"]=["TomasAI.IFM.Framework.Storage","TomasAI.IFM.Application.Storage"],
  ["NatsConnectionAndWire"]=["TomasAI.IFM.Framework.Messaging.Nats"],
  ["CoreFilesAndJobs"]=["TomasAI.IFM.Application.Api.Server.Core"],
  ["HarnessSourcesAndOutputs"]=["TomasAI.IFM.Application.Backtesting","TomasAI.IFM.Application.Backtesting.Worker","TomasAI.IFM.Application.Backtesting.RunHostV2"],
  ["EmulatorCheckpointAndDurability"]=["TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator"],
  ["NativeLibraryAndArchiveOwnership"]=["TomasAI.IFM.Application.MarketData.Rust","TomasAI.IFM.Application.Backtesting.Control"],
  ["RecordedClosingQuoteProvider"]=["TomasAI.IFM.Application.Backtesting.RunHostV2"],
  ["NormalInvocationAndMaterialization"]=["TomasAI.IFM.Application.Backtesting.CasePreparation","TomasAI.IFM.Application.Backtesting.CaseBindings"],
  ["OwnedResourceProvisioningAndRetirement"]=["TomasAI.IFM.Application.Backtesting.CaseResources"]
 };
 public static IReadOnlyList<string> RequiredAssemblyNames{get;}=Array.AsReadOnly(Owners.Values.SelectMany(v=>v).Append("TomasAI.IFM.Application.Backtesting.CaseAccess").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
 static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
 public static CaseAccessReferenceProof Verify(byte[] reviewedArtifact,QualificationSelection selection,Func<QualificationPin,byte[]> readVerified)
 {
  try{return VerifyCore(reviewedArtifact,selection,readVerified);}
  catch(Exception e)when(e is not CaseAccessException&&(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or IOException or OverflowException or BadImageFormatException))
  {throw new CaseAccessException("ACCESS.REFERENCE.INVALID_OR_UNAVAILABLE_ARTIFACT");}
 }
 static CaseAccessReferenceProof VerifyCore(byte[] reviewedArtifact,QualificationSelection selection,Func<QualificationPin,byte[]> readVerified)
 {
  ArgumentNullException.ThrowIfNull(readVerified);
  if(reviewedArtifact.Length is <2 or >4194304||!Hash(selection.TrustedQualificationSha256)||Digest(reviewedArtifact)!=selection.TrustedQualificationSha256||new[]{selection.ReferenceSha256,selection.CaseSha256,selection.QualifiedResolvedSha256}.Any(s=>!Hash(s)))Fail("TRUSTED_SELECTION");
  var d=Read<QualificationDocument>(reviewedArtifact);
  if(d.Schema!="IFM.Backtesting.AccessEffectQualification.v1"||d.Version!=1||d.Scope!="SourceAndComponentQualified"||d.Workload!="DailyFutures.v1"||!d.OptionsExcluded)Fail("SCOPE");
  Bind(d.ReferenceSha256,d.CaseSha256,d.QualifiedResolvedSha256,selection);
  if(d.Assemblies is not{Length:>0 and <=128}||selection.ExpectedAssemblies is not{Length:>0 and <=128})Fail("ASSEMBLIES");
  var selected=Assemblies(selection.ExpectedAssemblies);var assemblies=Assemblies(d.Assemblies);
  if(!selected.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(assemblies.Keys)||selected.Any(p=>p.Value!=assemblies[p.Key]))Fail("ASSEMBLY_SELECTION");
  if(RequiredAssemblyNames.Any(n=>!assemblies.ContainsKey(n)))Fail("REQUIRED_ASSEMBLY_OWNER");
  byte[] Pin(QualificationPin p,long maximum=536870912)
  {
   if(p is null||!Path.IsPathFullyQualified(p.Path)||p.Bytes is <1||p.Bytes>maximum||!Hash(p.Sha256))Fail("PIN");
   var bytes=readVerified(p);if(bytes.LongLength!=p.Bytes||Digest(bytes)!=p.Sha256)Fail("PIN_CHANGED");return bytes;
  }
  foreach(var a in d.Assemblies)
  {
   var bytes=Pin(a.File);try{using var pe=new PEReader(new MemoryStream(bytes,false));var md=pe.GetMetadataReader();if(!md.IsAssembly||md.GetString(md.GetAssemblyDefinition().Name)!=a.Name)Fail("ASSEMBLY_NAME");}catch(BadImageFormatException){Fail("ASSEMBLY_FORMAT");}
  }
  if(d.Components is not{Length:>0 and <=256}||d.Components.Any(c=>c is null)||d.Components.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=d.Components.Length||!RequiredReceiptKinds.All(k=>d.Components.Any(c=>c.Kind==k)))Fail("COMPONENT_COVERAGE");
  foreach(var c in d.Components)
  {
   if(!Id(c.Id)||!RequiredReceiptKinds.Contains(c.Kind,StringComparer.Ordinal)||c.AssemblyNames is not{Length:>0 and <=128}||c.AssemblyNames.Any(n=>!assemblies.ContainsKey(n))||c.SourcePins is not{Length:>0 and <=1024})Fail("COMPONENT_BINDING");
   foreach(var source in c.SourcePins)Pin(source,16777216);
   var original=Pin(c.OriginalEvidence,67108864);
   if(c.Kind=="NatsSocket")
   {
    if(c.Format!="NatsSocketComposite")Fail("NATS_COMPOSITE_REQUIRED");
    var composite=Read<QualificationNatsComposite>(original);
    if(composite.Schema!="IFM.Backtesting.NatsSocketQualification.v1"||composite.Version!=1||composite.Scope!="SourceAndComponentQualified"||composite.Status!="Passed"||composite.Negatives is not{Length:4}||composite.Negatives.Any(n=>n is null)||!new[]{"info","subject","fragment","endpoint"}.ToHashSet(StringComparer.Ordinal).SetEquals(composite.Negatives.Select(n=>n.Scenario)))Fail("NATS_COMPOSITE");
    NatsOriginal(Pin(composite.Positive,67108864),"positive");foreach(var negative in composite.Negatives)NatsOriginal(Pin(negative.Evidence,67108864),negative.Scenario);
   }
   else if(c.Format=="Trx")Trx(original);
   else if(c.Format=="JsonPassed")
   {
    var proof=Read<JsonElement>(original);if(proof.ValueKind!=JsonValueKind.Object||!proof.TryGetProperty("Status",out var status)||status.GetString()!="Passed")Fail("COMPONENT_STATUS");
    foreach(var property in new[]{"NormalApplicationStarted","ApplicationStarted","FinancialLifecycleExecuted","FullLifecycleExecuted","OriginalClusterStarted"})if(proof.TryGetProperty(property,out var flag)&&flag.ValueKind!=JsonValueKind.False)Fail("COMPONENT_SCOPE");
    if(!proof.TryGetProperty("Scope",out var scope)||string.IsNullOrWhiteSpace(scope.GetString()))Fail("COMPONENT_SCOPE");
    if(c.Kind is "PgResources" or "NatsSocket" or "Transactions")
    {
     var required=c.Kind switch{"PgResources"=>new[]{"ActualPGAndAuthenticatedNatsProvisioned","ActualForeignDatabaseConnectionRejected","ActualDatabaseArchiveDecodeAndAuthorityRetired","SecondFreshNamespaceOnExactOwnedInfrastructure","OwnedWindowsNatsGracefullyJoined"},"NatsSocket"=>new[]{"ActualSdkConnectionAndServerIdentity","DurableBrokerAcknowledgementWithBinaryPayloadSkip","ActualConsumerPayloadUnchangedAndAcknowledged","ActualSdkForeignSubjectDeniedAtSocketBeforeCompleteFrame","BrokerObserverReceivedNoForbiddenFrame"},_=>new[]{"Guarded.TelemetryFalse.SyncCommitAndAsyncRollback","Guarded.TelemetryTrue.SyncCommitAndAsyncRollback","CommitAfterSealRejectedBeforeSqlCommit","OwnedRollbackAndDisposalAfterSealCompleted"}};
     if(!proof.TryGetProperty("Checks",out var checks)||checks.ValueKind!=JsonValueKind.Array||!required.All(r=>checks.EnumerateArray().Any(v=>v.ValueKind==JsonValueKind.String&&v.GetString()==r)))Fail("ACTUAL_COMPONENT_CHECKS");
    }
    if(c.Kind=="History")
    {
     if(!proof.TryGetProperty("CoreSha256",out var core)||core.GetString()!=assemblies["TomasAI.IFM.Application.Api.Server.Core"].File.Sha256)Fail("HISTORY_REFERENCE");
     proof.TryGetProperty("Attempts",out var attempts);
     if(!proof.TryGetProperty("CacheBytesUnchanged",out var unchanged)||unchanged.ValueKind!=JsonValueKind.True||attempts.ValueKind!=JsonValueKind.Array||attempts.GetArrayLength()<2)Fail("HISTORY_REUSE");
     var scopes=new HashSet<string>(StringComparer.Ordinal);
     foreach(var attempt in attempts.EnumerateArray())
     {if(!attempt.TryGetProperty("FreshImportScope",out var import)||!Guid.TryParse(import.GetString(),out var id)||id==Guid.Empty||!scopes.Add(import.GetString()!))Fail("HISTORY_FRESH_SCOPE");var usage=attempt.GetProperty("Usage");if(usage.GetProperty("HistoricalCalculations").GetInt64()!=0||usage.GetProperty("CacheHits").GetInt64()!=usage.GetProperty("ExpectedSessions").GetInt64()||usage.GetProperty("OriginalFilesVerified").ValueKind!=JsonValueKind.True)Fail("HISTORY_REUSE");}
    }
    if(c.Kind=="Materialization")
    {var has=proof.TryGetProperty("CaseSha256",out var cs)||proof.TryGetProperty("HistoricalCaseSha256",out cs);if(!has||cs.GetString()!=selection.CaseSha256)Fail("MATERIALIZATION_CASE");if(proof.GetProperty("EveryOriginalByteHashMatched").ValueKind!=JsonValueKind.True||proof.GetProperty("WorkerAdminRights").ValueKind!=JsonValueKind.False||proof.GetProperty("ActualInputFiles").GetInt64()<1||proof.GetProperty("ActualInputFiles").GetInt64()!=proof.GetProperty("PlannedInputFiles").GetInt64()||proof.GetProperty("NativeRightsExercised").GetInt64()<1||proof.GetProperty("ImmutableWritesDenied").GetInt64()<1)Fail("MATERIALIZATION_PROOF");}
   }
   else Fail("COMPONENT_FORMAT");
   if(c.Kind is "PgResources" or "Transactions" or "History" or "Materialization"&&c.Format!="JsonPassed")Fail("ACTUAL_COMPONENT_RECEIPT_REQUIRED");
  }
  if(d.Planes is not{Length:9}||d.Planes.Any(p=>p is null)||!RequiredPlanes.ToHashSet(StringComparer.Ordinal).SetEquals(d.Planes.Select(p=>p.Id))||d.Planes.Select(p=>p.Id).Distinct().Count()!=9)Fail("PLANES");
  foreach(var p in d.Planes)
  {if(p.AssemblyNames is not{Length:>0}||Owners[p.Id].Any(n=>!p.AssemblyNames.Contains(n,StringComparer.Ordinal))||p.AssemblyNames.Any(n=>!assemblies.ContainsKey(n))||p.ComponentIds is not{Length:>0}||p.ComponentIds.Any(id=>!d.Components.Any(c=>c.Id==id&&c.AssemblyNames.Intersect(p.AssemblyNames,StringComparer.Ordinal).Any())))Fail("PLANE_BINDING");}
  var review=Read<QualificationReview>(Pin(d.IndependentReview,4194304));
  if(review.Schema!="IFM.Backtesting.AccessEffectIndependentReview.v1"||review.Version!=1||review.Scope!=d.Scope||review.Decision!="Accepted")Fail("INDEPENDENT_REVIEW");
  Bind(review.ReferenceSha256,review.CaseSha256,review.QualifiedResolvedSha256,selection);
  if(review.Planes is null||review.ComponentEvidenceSha256s is null||!RequiredPlanes.ToHashSet(StringComparer.Ordinal).SetEquals(review.Planes)||!Assemblies(review.Assemblies).OrderBy(x=>x.Key).SequenceEqual(assemblies.OrderBy(x=>x.Key))||!d.Components.Select(c=>c.OriginalEvidence.Sha256).ToHashSet(StringComparer.Ordinal).SetEquals(review.ComponentEvidenceSha256s))Fail("REVIEW_BINDING");
  return new(selection);
 }
 static Dictionary<string,QualificationAssembly> Assemblies(QualificationAssembly[] a)
 {if(a is not{Length:>0 and <=128}||a.Any(x=>x is null||!Id(x.Name))||a.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=a.Length)Fail("ASSEMBLIES");return a.ToDictionary(x=>x.Name,StringComparer.Ordinal);}
 static void Bind(string reference,string @case,string resolved,QualificationSelection s){if(reference!=s.ReferenceSha256||@case!=s.CaseSha256||resolved!=s.QualifiedResolvedSha256)Fail("IDENTITY");}
 static T Read<T>(byte[] bytes)
 {
  try{using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=32});Duplicates(doc.RootElement);return JsonSerializer.Deserialize<T>(bytes,Json)??throw new JsonException();}
  catch(JsonException){Fail("JSON");throw;}
 }
 static void Duplicates(JsonElement e){if(e.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var p in e.EnumerateObject()){if(!names.Add(p.Name))Fail("DUPLICATE_JSON");Duplicates(p.Value);}}else if(e.ValueKind==JsonValueKind.Array)foreach(var v in e.EnumerateArray())Duplicates(v);}
 static void Trx(byte[] bytes)
 {
  try{using var input=new MemoryStream(bytes,false);using var xml=System.Xml.XmlReader.Create(input,new(){DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=67108864});var d=XDocument.Load(xml);var c=d.Descendants().Single(e=>e.Name.LocalName=="Counters");int Number(string name)=>int.Parse(c.Attribute(name)?.Value??"-1",System.Globalization.CultureInfo.InvariantCulture);var total=Number("total");if(total is <1 or >1000000||Number("passed")!=total||Number("failed")!=0||Number("notExecuted")!=0||d.Descendants().Count(e=>e.Name.LocalName=="UnitTestResult"&&e.Attribute("outcome")?.Value=="Passed")!=total)Fail("TRX_FAILED_OR_INCOMPLETE");}
  catch(Exception e)when(e is System.Xml.XmlException or InvalidOperationException or FormatException or OverflowException){Fail("TRX_INVALID");}
 }
 static void NatsOriginal(byte[] bytes,string scenario)
 {
  var d=Read<JsonElement>(bytes);bool positive=scenario=="positive";
  if(d.GetProperty("Status").GetString()!="Passed"||d.GetProperty("Scenario").GetString()!=scenario||d.GetProperty("ExpectedFatalViolation").GetBoolean()==positive||d.GetProperty("GracefulInfrastructureJoin").ValueKind!=JsonValueKind.True||d.GetProperty("NormalApplicationStarted").ValueKind!=JsonValueKind.False||d.GetProperty("FinancialLifecycleExecuted").ValueKind!=JsonValueKind.False||d.GetProperty("FixtureObserverNotApplication").ValueKind!=JsonValueKind.True||d.GetProperty("Access").GetProperty("Faulted").GetBoolean()==positive)Fail("NATS_SCENARIO_SCOPE");
  var common=new[]{"ActualSdkConnectionAndServerIdentity","ActualJetStreamOwnedStream","DurableBrokerAcknowledgementWithBinaryPayloadSkip","ActualConsumerPayloadUnchangedAndAcknowledged"};
  var specific=scenario switch{"positive"=>new[]{"ActualPartialHeaderAndReturnedByteCountsPreserved","ActualSdkReconnectAfterAuthorisedServerKickUsesPinnedFactory","PositiveSdkLifecycleHasNoGuardFault"},"info"=>new[]{"ActualInfoServerMismatchRejectedBeforeCredentials"},"subject"=>new[]{"ActualSdkForeignSubjectRejected"},"fragment"=>new[]{"FragmentedUndeclaredHeaderDeniedBeforeCompletingBrokerFrame"},"endpoint"=>new[]{"ForeignReconnectEndpointRejectedBeforeTcp"},_=>throw new CaseAccessException("ACCESS.REFERENCE.NATS_SCENARIO")};
  var required=common.Concat(specific).Concat(positive?Array.Empty<string>():new[]{"ActualViolationIrreversiblyLatchesCaseFailure","IndependentBrokerObserverReceivedNoForbiddenFrame"});var checks=d.GetProperty("Checks");if(!required.All(r=>checks.EnumerateArray().Any(c=>c.ValueKind==JsonValueKind.String&&c.GetString()==r)))Fail("NATS_ACTUAL_CHECKS");
 }
 static bool Hash(string? s)=>s is{Length:64}&&s.All(char.IsAsciiHexDigitLower);
 static bool Id(string? s)=>s is{Length:>0 and <=256}&&s.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '-' or '_');
 static string Digest(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
 [System.Diagnostics.CodeAnalysis.DoesNotReturn]static void Fail(string code)=>throw new CaseAccessException("ACCESS.REFERENCE."+code);
}
