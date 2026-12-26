using Ifm.SnapshotNormalQualification;
using System.Text.Json.Nodes;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
public sealed record PreparationOwnerAdmission(int Version,string Contract,bool RootAdmitted,WorkerPinnedFile OwnerPackage,WorkerPinnedFile ChildPackage,WorkerPinnedFile ComponentProfile,WorkerPinnedFile SourceArtifact,WorkerPinnedFile AdministrativeResources,WorkerPinnedFile PostgresInitializer,PreparationInfrastructurePins Infrastructure,string InputRoot,string NormalEnvironment);
public sealed class PreparationOwnedPreflight(PreparationOwnerAdmission admission,PreparationComponentProfile profile):ICaseControlPreflight
{
 public Task<QualifiedControlCase> VerifyAsync(JsonObject submittedInputs,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();if(admission.Version!=1||admission.Contract!="PreparationOwnerAdmission.v1"||!admission.RootAdmitted||admission.NormalEnvironment!="Backtesting")throw new InvalidDataException("NORMAL.OWNER.ROOT_ADMISSION_REQUIRED");
  var source=PreparationInputs.Read(admission.SourceArtifact,admission.InputRoot,profile);
  if(submittedInputs.Count!=2||submittedInputs["schemaVersion"]?.GetValue<int>()!=2||submittedInputs["caseSha256"]?.GetValue<string>()!=source.InputPin.Sha256)throw new InvalidDataException("NORMAL.OWNER.EXACT_ORIGINAL_CASE_REQUIRED");
  var ns=source.Recipe.PreparationNs;var at=TomasAI.IFM.Application.Backtesting.Replay.ReplayInputMerge.ClockInstant(ns);
  var qualification=WorkerV2Files.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Contract="PreparationOwnedQualification.v1",admission.ChildPackage,admission.ComponentProfile,admission.SourceArtifact},WorkerV2Files.Json));
  // The generic control cut follows ORIGINAL source time. Physical supervision remains the original UTC/monotonic budget.
  return Task.FromResult(new QualifiedControlCase(source.InputPin.Sha256,qualification,at,at.AddTicks(1)));
 }
}
