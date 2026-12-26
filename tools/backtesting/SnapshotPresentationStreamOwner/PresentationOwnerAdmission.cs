using Ifm.SnapshotNormalQualification;
using System.Text.Json.Nodes;
using Ifm.SnapshotPresentationStreamOwner;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed record PresentationOwnerAdmission(int Version,string Contract,bool RootAdmitted,WorkerPinnedFile OwnerPackage,WorkerPinnedFile ChildPackage,WorkerPinnedFile ComponentProfile,WorkerPinnedFile SourceArtifact,WorkerPinnedFile AdministrativeResources,WorkerPinnedFile PostgresInitializer,PresentationInfrastructurePins Infrastructure,string InputRoot,string NormalEnvironment);
public sealed class PresentationOwnedPreflight(PresentationOwnerAdmission admission,NormalAuditComponentProfile profile):ICaseControlPreflight
{
 public Task<QualifiedControlCase> VerifyAsync(JsonObject submittedInputs,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();PresentationComponentValidation.RequireAdmission(admission,true);
  var source=NormalAuditSourceArtifactReader.Read(admission.SourceArtifact,admission.InputRoot,profile.SourceProfile);
  profile.ValidateNativeSubject(source.ExpectedCase);
  if(submittedInputs.Count!=2||submittedInputs["schemaVersion"]?.GetValue<int>()!=2||submittedInputs["caseSha256"]?.GetValue<string>()!=source.Artifact.ExpectedCase.Sha256)throw new InvalidDataException("NORMAL.OWNER.EXACT_ORIGINAL_CASE_REQUIRED");
  var signal=source.ExpectedCase.Snapshots[0].ObservationCut.Value!.SignalCreatedNs.Value!;
  if(signal.NumericType!=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyNumericType.Int64||signal.Unit!="nanoseconds")throw new InvalidDataException("NORMAL.OWNER.ORIGINAL_SOURCE_TIME_REQUIRED");
  var ns=long.Parse(signal.ExactText!,System.Globalization.CultureInfo.InvariantCulture);var at=DateTimeOffset.UnixEpoch.AddTicks(ns/100);
  var qualification=WorkerV2Files.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Contract="NormalPresentationOwnedQualification.v1",admission.ChildPackage,admission.ComponentProfile,admission.SourceArtifact},WorkerV2Files.Json));
  // The generic control cut follows ORIGINAL source time. Physical supervision remains the original UTC/monotonic budget.
  return Task.FromResult(new QualifiedControlCase(source.Artifact.ExpectedCase.Sha256,qualification,at,at.AddTicks(1)));
 }
}
