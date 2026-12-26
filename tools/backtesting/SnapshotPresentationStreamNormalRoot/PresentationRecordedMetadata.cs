using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
/// <summary>Explicit recorded-case display DATA, never live market or financial authority.</summary>
public sealed record PresentationRecordedMetadata(string Contract,string Namespace,string EvaluationScopeId,DateOnly ValueDate,long OriginalNanoseconds,FuturesContractV3ReadModel Definition,WorkerPinnedFile ActualSnapshotSource,WorkerPinnedFile DefinitionData,WorkerPinnedFile DefinitionRawSource,string Classification)
{
 public const string Scope="RecordedCasePresentationModel.NotLiveMarketAuthority.NoFinancialPermission";
 public void Require()
 {
  if(Classification!=Scope||Contract is not{Length:10}||!Contract.StartsWith("ES",StringComparison.Ordinal)||ValueDate==default||OriginalNanoseconds<=0||string.IsNullOrWhiteSpace(Namespace)||string.IsNullOrWhiteSpace(EvaluationScopeId)||Definition.ContractId!=Contract||Definition.Symbol!="ES"||Definition.Dataset!="GLBX.MDP3"||Definition.PublisherId==0||Definition.InstrumentId==0||Definition.MultiplierValue!=50||Definition.TickSize!=.25m||string.IsNullOrWhiteSpace(Definition.EvidenceId)||ActualSnapshotSource.Bytes is <1 or >33554432||DefinitionData.Bytes is <1 or >1048576)throw new InvalidDataException("PRESENTATION.STREAM.BOUND_RECORDED_METADATA_REQUIRED");
  if(DefinitionRawSource.Bytes is <1 or >33554432)throw new InvalidDataException("PRESENTATION.STREAM.DEFINITION_RAW_SOURCE_BOUND");var rawDefinition=PresentationRecordedDefinitionSource.Decode(ReadPinned(DefinitionRawSource,33554432));if(!MessagePackSerializer.Serialize(rawDefinition).AsSpan().SequenceEqual(MessagePackSerializer.Serialize(Definition)))throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_REFERENCE_PAYLOAD_DATA_REQUIRED");
  var source=ReadPinned(ActualSnapshotSource,33554432);var model=ReadPinned(DefinitionData,1048576);
  var actual=JsonSerializer.Deserialize<FuturesContractV3ReadModel>(model,new JsonSerializerOptions{PropertyNameCaseInsensitive=false})??throw new InvalidDataException("PRESENTATION.STREAM.DEFINITION_MODEL_ABSENT");
  if(!MessagePackSerializer.Serialize(actual).AsSpan().SequenceEqual(MessagePackSerializer.Serialize(Definition)))throw new InvalidDataException("PRESENTATION.STREAM.DEFINITION_NOT_BOUND_TO_PINNED_DATA");
  using var json=JsonDocument.Parse(source);var snapshots=json.RootElement.GetProperty("snapshots").EnumerateArray().ToArray();if(snapshots.Length!=4||!snapshots.All(s=>s.GetProperty("identity").GetProperty("namespace").GetString()==Namespace&&s.GetProperty("identity").GetProperty("evaluationScopeId").GetString()==EvaluationScopeId&&s.GetProperty("instrumentSession").GetProperty("value").GetProperty("contract").GetProperty("value").GetString()==Contract&&s.GetProperty("instrumentSession").GetProperty("value").GetProperty("valueDate").GetProperty("value").GetString()==ValueDate.ToString("yyyy-MM-dd")&&s.GetProperty("observationCut").GetProperty("value").GetProperty("signalCreatedNs").GetProperty("value").GetProperty("exactText").GetString()==OriginalNanoseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)))throw new InvalidDataException("PRESENTATION.STREAM.ORIGINAL_SNAPSHOT_SUBJECT_OR_TIME_CONFLICT");
 }
 static byte[] ReadPinned(WorkerPinnedFile pin,long maximum){var b=WorkerV2Files.Read(pin.Path,maximum);if(b.LongLength!=pin.Bytes||WorkerV2Files.Hash(b)!=pin.Sha256)throw new InvalidDataException("PRESENTATION.STREAM.METADATA_PIN_CHANGED");return b;}
}
public sealed class RecordedPresentationClock(long originalNs):TimeProvider
{
 public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddTicks(checked(originalNs/100+(originalNs%100==0?0:1)));
}

