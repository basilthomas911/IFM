using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed record PresentationProfileManifest(int Version,string Contract,WorkerPinnedFile SourceShapeProfile,WorkerPinnedFile Effects,
 WorkerPinnedFile OriginalAcceptedArchive,WorkerPinnedFile OriginalAcceptedArchiveVerification,WorkerPinnedFile NativeExecutable,WorkerPinnedFile NativeInput,WorkerPinnedFile RecordedMetadata,WorkerPinnedFile DefinitionBySymbol);
public sealed record PresentationEffects(int Version,string Contract,bool OwnedReadModelImport,bool ReadOnlyNormalQuery,bool OwnedNats,bool NativeReadOnlyUi,bool StrategyEvaluation,bool FinancialCommit,bool NativeMarketData,bool DevelopmentResources,bool OwnedReferenceMetadataImport,bool OwnedProjectionStageRestore);
/// <summary>SourceShapeProfile supplies only the already qualified bounded recorded-audit fixture decoder. Its audit permissions do not admit this role.</summary>
public sealed record PresentationComponentProfile(PresentationProfileManifest Presentation,Ifm.SnapshotNormalQualification.NormalAuditComponentProfile SourceProfile,
 SnapshotRuntimeProfileBinding Binding,EsDailyCanonicalLimits Limits)
{
 public const string ProfileId="NormalPresentationComponent.v1";
 public NormalAuditComponentProfileManifest Manifest=>SourceProfile.Manifest;
 public static implicit operator Ifm.SnapshotNormalQualification.NormalAuditComponentProfile(PresentationComponentProfile p)=>p.SourceProfile;
 public static PresentationComponentProfile Read(WorkerPinnedFile pin)
 {
  WorkerV2Files.Verify(pin);var p=WorkerV2Files.ReadJson<PresentationProfileManifest>(pin.Path,1048576);
  if(p.Version!=1||p.Contract!=ProfileId)throw new InvalidDataException("PRESENTATION.PROFILE.EXACT_COMPONENT_REQUIRED");
  foreach(var f in new[]{p.SourceShapeProfile,p.Effects,p.OriginalAcceptedArchive,p.OriginalAcceptedArchiveVerification,p.NativeExecutable,p.NativeInput,p.RecordedMetadata,p.DefinitionBySymbol})WorkerV2Files.Verify(f);
  ValidateRecordedArchive(p.OriginalAcceptedArchive,p.OriginalAcceptedArchiveVerification);
  ValidateNativeInput(p.NativeExecutable,p.NativeInput);var metadata=WorkerV2Files.ReadJson<Ifm.SnapshotPresentationStreamNormalRoot.PresentationRecordedMetadata>(p.RecordedMetadata.Path,1048576);Ifm.SnapshotPresentationStreamNormalRoot.PresentationRecordedMetadataImport.ReadOriginals(metadata,p.DefinitionBySymbol);
  var effect=WorkerV2Files.ReadJson<PresentationEffects>(p.Effects.Path,65536);
  if(effect!=new PresentationEffects(1,"NormalPresentationRecordedStreamEffects.v1",true,true,true,true,false,false,false,false,true,true))throw new InvalidDataException("PRESENTATION.PROFILE.CLOSED_EFFECTS_REQUIRED");
  var source=Ifm.SnapshotNormalQualification.NormalAuditComponentProfile.Read(p.SourceShapeProfile);
  var manifest=source.Binding.Manifest with{ProfileId=ProfileId,EffectPolicySha256=p.Effects.Sha256,
   Recipe=new("NormalPresentationComponent.Resources.v1",true,true,false,"NonExecuting",["ReadOnlyPresentation"]),
   EnforcingOwners=source.Binding.Manifest.EnforcingOwners.SetItem("NormalComposition","NormalRoot.RecordedFourQueryActorStream.v1").SetItem("AuditDelivery","ImportedRecordedSource.ReadModelOnly.v1")};
  return new(p,source,new(manifest,source.Binding.Resources,new EsDailyHandoffCapability(ProfileId,false,false),pin.Sha256),source.Limits);
 }
 public static void ValidateRecordedArchive(WorkerPinnedFile archive,WorkerPinnedFile verification)
 {
  if(archive.Bytes is <1 or >33554432||verification.Bytes is <1 or >1048576)throw new InvalidDataException("PRESENTATION.PROFILE.ARCHIVE_INPUT_BOUND");
  using var v=System.Text.Json.JsonDocument.Parse(WorkerV2Files.Read(verification.Path,1048576));var e=v.RootElement;
  if(!e.GetProperty("Accepted").GetBoolean()||e.GetProperty("Failures").GetArrayLength()!=0||e.GetProperty("Counts").GetProperty("Sources").GetInt32()!=28||e.GetProperty("Counts").GetProperty("Snapshots").GetInt32()!=4||e.GetProperty("Counts").GetProperty("Operators").GetInt32()!=20||e.GetProperty("Counts").GetProperty("Finalizations").GetInt32()!=4||!e.GetProperty("Inputs").EnumerateArray().Any(x=>x.GetProperty("Path").GetString()==archive.Path&&x.GetProperty("Bytes").GetInt64()==archive.Bytes&&x.GetProperty("Sha256").GetString()==archive.Sha256))throw new InvalidDataException("PRESENTATION.PROFILE.INDEPENDENT_ARCHIVE_SOURCE_PROOF_REQUIRED");
 }
 public static void ValidateNativeInput(WorkerPinnedFile executable,WorkerPinnedFile input)
 {
  if(executable.Bytes is <1 or >134217728||input.Bytes is <1 or >16384)throw new InvalidDataException("PRESENTATION.PROFILE.NATIVE_INPUT_BOUND");
  using var d=System.Text.Json.JsonDocument.Parse(WorkerV2Files.Read(input.Path,16384));var v=d.RootElement;
  string[] names=["schema","nats_endpoint","namespace","evaluation_scope_id","contract","value_date","financial_permission","maximum_output_bytes","window_seconds","visual_fixture_path","visual_fixture_sha256","selected_evaluation_id"];
  if(v.EnumerateObject().Count()!=names.Length||!v.EnumerateObject().Select(p=>p.Name).ToHashSet(StringComparer.Ordinal).SetEquals(names)||v.GetProperty("schema").GetString()!="SnapshotPresentationRecordedStream.v1"||v.GetProperty("nats_endpoint").GetString()!="nats://127.0.0.1:14222"||v.GetProperty("financial_permission").GetBoolean()||v.GetProperty("maximum_output_bytes").GetInt32()!=8388608||v.GetProperty("window_seconds").GetInt32()!=38)throw new InvalidDataException("PRESENTATION.PROFILE.NATIVE_CLOSED_READONLY_INPUT_REQUIRED");
  var path=v.GetProperty("visual_fixture_path").GetString()??throw new InvalidDataException("PRESENTATION.PROFILE.VISUAL_INPUT_REQUIRED");WorkerV2Files.RequireSafePath(path);var size=new FileInfo(path).Length;if(size is <1 or >65536)throw new InvalidDataException("PRESENTATION.PROFILE.VISUAL_INPUT_BOUND");WorkerV2Files.Verify(new(path,size,v.GetProperty("visual_fixture_sha256").GetString()!));
 }
 public void ValidateNativeSubject(EsDailySnapshotCase source)
 {
  using var d=System.Text.Json.JsonDocument.Parse(WorkerV2Files.Read(Presentation.NativeInput.Path,16384));var v=d.RootElement;var first=source.Snapshots[0];
  var metadata=WorkerV2Files.ReadJson<Ifm.SnapshotPresentationStreamNormalRoot.PresentationRecordedMetadata>(Presentation.RecordedMetadata.Path,1048576);metadata.Require();using var actualMetadataSource=System.Text.Json.JsonDocument.Parse(WorkerV2Files.Read(metadata.ActualSnapshotSource.Path,33554432));var observed=actualMetadataSource.RootElement.GetProperty("snapshots").EnumerateArray().Select(s=>(Id:s.GetProperty("identity").GetProperty("evaluationId").GetString(),Hash:s.GetProperty("snapshotHash").GetString())).ToArray();if(observed.Length!=4||!observed.ToHashSet().SetEquals(source.Snapshots.Select(s=>((string?)s.Identity.EvaluationId,s.SnapshotHash))))throw new InvalidDataException("PRESENTATION.STREAM.EXACT_METADATA_SOURCE_SNAPSHOT_BINDING_REQUIRED");
  if(source.Snapshots.Length!=4||source.Snapshots.Any(s=>s.Identity.Namespace!=first.Identity.Namespace||s.Identity.EvaluationScopeId!=first.Identity.EvaluationScopeId||s.Identity.GroupId!=first.Identity.GroupId)||!source.Snapshots.Any(s=>s.Identity.EvaluationId==v.GetProperty("selected_evaluation_id").GetString())||v.GetProperty("namespace").GetString()!=first.Identity.Namespace||v.GetProperty("evaluation_scope_id").GetString()!=first.Identity.EvaluationScopeId||v.GetProperty("contract").GetString()!=first.InstrumentSession.Value?.Contract.Value||v.GetProperty("value_date").GetString()!=first.InstrumentSession.Value?.ValueDate.Value)throw new InvalidDataException("PRESENTATION.PROFILE.EXACT_RECORDED_SOURCE_SUBJECT_REQUIRED");
 }
}
