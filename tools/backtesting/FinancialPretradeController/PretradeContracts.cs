using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeController;
public sealed record PretradeControlManifest(int Version,string Contract,WorkerControllerFenceSubject Subject,Guid ControllerId,long ControllerEpoch,Guid WorkerToken,string ProtocolRoot,WorkerProcessIdentity ControllerProcess);
public sealed record PretradePreparedChild(WorkerPinnedFile Invocation,WorkerPinnedFile Executable,string ProtocolRoot,Guid WorkerToken,IReadOnlyDictionary<string,string> Environment);
public sealed record PretradeChildReady(int Version,string Contract,Guid RunId,long Generation,Guid WorkerToken,Guid ControllerId,long ControllerEpoch,WorkerProcessIdentity Actual,WorkerPinnedFile ActualStartupObservation);
public sealed record PretradeChildResult(int Version,string Contract,Guid RunId,long Generation,Guid WorkerToken,WorkerPinnedFile ActualStartupObservation,WorkerPinnedFile ActualFinancialReadback,WorkerPinnedFile ActualJoinedOwners);
public sealed class FinancialPretradePreflight(WorkerPinnedFile input,WorkerPinnedFile profile,WorkerPinnedFile package,DateTimeOffset scenarioUtc):ICaseControlPreflight
{
 public const int InputSchemaVersion=2;
 public static JsonObject CreateStartInput(WorkerPinnedFile pin)=>new(){{"schemaVersion",InputSchemaVersion},{"caseSha256",pin.Sha256}};
 public Task<QualifiedControlCase> VerifyAsync(JsonObject value,CancellationToken token)
 {token.ThrowIfCancellationRequested();foreach(var p in new[]{input,profile,package})WorkerV2Files.Verify(p);if(value.Count!=2||value["schemaVersion"]?.GetValue<int>()!=InputSchemaVersion||value["caseSha256"]?.GetValue<string>()!=input.Sha256)throw new InvalidDataException("PRETRADE.EXACT_CASE_REQUIRED");var qualification=WorkerV2Files.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Contract="FinancialPretradeQualification.v1",input,profile,package},WorkerV2Files.Json));return Task.FromResult(new QualifiedControlCase(input.Sha256,qualification,scenarioUtc,scenarioUtc.AddTicks(1)));}
}
