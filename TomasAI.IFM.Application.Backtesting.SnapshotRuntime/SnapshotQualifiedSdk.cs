using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotSdkSelection(WorkerPinnedFile QualificationReceipt,ImmutableDictionary<string,WorkerPinnedFile> Owners);
/// <summary>Explicit consumed fork selection; the approved exact hashes come from executed isolated SP09a receipts.</summary>
public sealed class SnapshotQualifiedSdk
{
 public static ImmutableDictionary<string,string> ApprovedPins {get;}=new Dictionary<string,string>{
  ["NATS.Client.Core"]="9b9c544e06a6f9e2f90b46273b2b7d0545e4ed57b96e7d2a7790907e65e29f27",
  ["NATS.Client.JetStream"]="dbf00f49547430d954762145caed0354d454544365fdc60ebc8a8047ccf2a78c",
  ["TomasAI.IFM.Framework.Messaging.Nats"]="f4ccb05a2717fb3e39ca302eef13f1ebe598c0571f8ee9860d0809e68c02951d",
  ["TomasAI.IFM.Application.Backtesting.CaseSupervision"]="e2d0ca9df755ce87245924315065521e02b055c997b106f4b61eb6c9620e1cee"}.ToImmutableDictionary(StringComparer.Ordinal);
 readonly object budget;
 SnapshotQualifiedSdk(object budget)=>this.budget=budget;
 public static void Verify(SnapshotSdkSelection selection)
 {
  WorkerV2Files.Verify(selection.QualificationReceipt);var bytes=WorkerV2Files.Read(selection.QualificationReceipt.Path,1024*1024);WorkerV2Files.RejectDuplicateProperties(bytes);using var doc=JsonDocument.Parse(bytes);var r=doc.RootElement;
  if(r.GetProperty("Schema").GetString()!="IFM.Backtesting.SP09aPinnedSdkQualification.v1"||r.GetProperty("Status").GetString()!="PassedComponentScopeOnly"||r.GetProperty("Scenarios").GetInt32()!=25||r.GetProperty("IndependentNativeJoins").GetInt32()!=7||r.GetProperty("PrivatePortAfterAll").GetInt32()!=0||selection.Owners.Count!=ApprovedPins.Count)throw new InvalidDataException("SNAPSHOT.SDK.QUALIFICATION_SCOPE_OR_OWNER_COUNT");
  foreach(var approved in ApprovedPins){if(!selection.Owners.TryGetValue(approved.Key,out var pin)||pin.Sha256!=approved.Value||Path.GetFileName(pin.Path)!=approved.Key+".dll"||r.GetProperty("Owners").GetProperty(approved.Key).GetString()!=approved.Value)throw new InvalidDataException("SNAPSHOT.SDK.UNQUALIFIED_OWNER");WorkerV2Files.Verify(pin);}
 }
 public static SnapshotQualifiedSdk Install(SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner)
 {
  if(!binding.Manifest.Recipe.RequiresNats||binding.Manifest.Sdk is not{} selection||owner.Profile!=binding.Resources)throw new InvalidDataException("SNAPSHOT.SDK.PROFILE_BINDING");Verify(selection);
  var supervision=typeof(AttemptSupervisor).Assembly;if(WorkerV2Files.Hash(File.ReadAllBytes(supervision.Location))!=selection.Owners[supervision.GetName().Name!].Sha256)throw new InvalidDataException("SNAPSHOT.SDK.SUPERVISOR_OWNER_CHANGED");
  foreach(var name in new[]{"NATS.Client.Core","NATS.Client.JetStream","TomasAI.IFM.Framework.Messaging.Nats"}){
   var pin=selection.Owners[name];var existing=AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a=>a.GetName().Name==name);
   if(existing is not null&&WorkerV2Files.Hash(File.ReadAllBytes(existing.Location))!=pin.Sha256)throw new InvalidDataException("SNAPSHOT.SDK.AMBIENT_OWNER_REFUSED");
   var actual=existing??AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(pin.Path));if(WorkerV2Files.Hash(File.ReadAllBytes(actual.Location))!=pin.Sha256)throw new InvalidDataException("SNAPSHOT.SDK.LOADED_OWNER_CHANGED");
  }
  var messaging=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="TomasAI.IFM.Framework.Messaging.Nats");var type=messaging.GetType("TomasAI.IFM.Framework.Messaging.NatsJetStream.SupervisorNatsBufferBudget",true)!;var budget=Activator.CreateInstance(type,owner)!;
  type.GetMethod("Install")!.Invoke(budget,null);return new(budget);
 }
 public object Snapshot()=>budget.GetType().GetMethod("Snapshot")!.Invoke(budget,null)!;
 public IDisposable EstablishedCleanup()=>(IDisposable)budget.GetType().GetMethod("BeginEstablishedCleanup")!.Invoke(budget,null)!;
}
