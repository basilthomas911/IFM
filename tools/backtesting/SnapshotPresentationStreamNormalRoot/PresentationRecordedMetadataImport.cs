using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
/// <summary>The controller implements its original current-owner/effect/deadline fence.
/// Caller owns ONE transaction; failure must roll it back. The query child never receives this port.</summary>
public interface IPresentationRecordedMetadataImportFence{void Require();}
public sealed record PresentationActualMetadataImport(WorkerPinnedFile ContractOriginal,WorkerPinnedFile BySymbolOriginal,string ActualContract,string ExactContractRowSha256,string ExactBySymbolRowSha256,bool StrategyEvaluated=false,bool FinancialPermission=false);
public static class PresentationRecordedMetadataImport
{
 public const int MaximumRowBytes=1048576;
 public const string ReadContract="SELECT CASE WHEN octet_length(to_jsonb(t)::text)<=1048576 THEN to_jsonb(t)::text ELSE NULL END FROM securities.futures_contract t WHERE contractid=$1 LIMIT 2 FOR UPDATE";
 public const string ReadBySymbol="SELECT CASE WHEN octet_length(to_jsonb(t)::text)<=1048576 THEN to_jsonb(t)::text ELSE NULL END FROM securities.futures_contract_by_symbol t WHERE symbol=$1 AND rollover=$2 AND ontherun=$3 AND lasttradedate=$4 LIMIT 2 FOR UPDATE";
 public const string InsertContract="INSERT INTO securities.futures_contract SELECT * FROM jsonb_populate_record(NULL::securities.futures_contract,$1::jsonb)";
 public const string InsertBySymbol="INSERT INTO securities.futures_contract_by_symbol SELECT * FROM jsonb_populate_record(NULL::securities.futures_contract_by_symbol,$1::jsonb)";
 public static (string Contract,string BySymbol) ReadOriginals(PresentationRecordedMetadata metadata,WorkerPinnedFile bySymbol)
 {
  metadata.Require();if(bySymbol.Bytes is <1 or >33554432)throw new InvalidDataException("PRESENTATION.METADATA.SOURCE_BYTE_BOUND");var bytes=WorkerV2Files.Read(bySymbol.Path,33554432);if(bytes.Length!=bySymbol.Bytes||WorkerV2Files.Hash(bytes)!=bySymbol.Sha256)throw new InvalidDataException("PRESENTATION.METADATA.EXACT_SOURCE_PIN");WorkerV2Files.RejectDuplicateProperties(bytes);
  var contractBytes=WorkerV2Files.Read(metadata.DefinitionRawSource.Path,33554432);if(contractBytes.Length!=metadata.DefinitionRawSource.Bytes||WorkerV2Files.Hash(contractBytes)!=metadata.DefinitionRawSource.Sha256)throw new InvalidDataException("PRESENTATION.METADATA.CONTRACT_SOURCE_CHANGED");
  using var contract=JsonDocument.Parse(contractBytes);using var symbol=JsonDocument.Parse(bytes);var rows=symbol.RootElement.GetProperty("Tables").GetProperty("ActualNativeFuturesContractBySymbolRows");if(rows.GetArrayLength()!=1)throw new InvalidDataException("PRESENTATION.METADATA.EXACT_BY_SYMBOL_ROW_REQUIRED");
  var actualRow=rows[0];var first=contract.RootElement.GetProperty("Tables").GetProperty("ActualNativeFuturesContractRows")[0];
  if(!JsonElement.DeepEquals(first,actualRow))throw new InvalidDataException("PRESENTATION.METADATA.ACTUAL_NORMAL_TABLE_PROJECTIONS_CONFLICT");
  var codecInput=new JsonObject{["Tables"]=new JsonObject{["ActualNativeFuturesContractRows"]=new JsonArray(JsonNode.Parse(actualRow.GetRawText()))}};
  var decoded=PresentationRecordedDefinitionSource.Decode(JsonSerializer.SerializeToUtf8Bytes(codecInput));if(!MessagePackSerializer.Serialize(decoded).AsSpan().SequenceEqual(MessagePackSerializer.Serialize(metadata.Definition)))throw new InvalidDataException("PRESENTATION.METADATA.SAME_NORMAL_REFERENCE_CODEC_REQUIRED");
  var a=first.GetRawText();var b=actualRow.GetRawText();if(Encoding.UTF8.GetByteCount(a)>MaximumRowBytes||Encoding.UTF8.GetByteCount(b)>MaximumRowBytes)throw new InvalidDataException("PRESENTATION.METADATA.ROW_BYTE_BOUND");return(a,b);
 }
 public static async Task<PresentationActualMetadataImport> ImportAsync(IEnlistedPostgresTransaction actualControllerTransaction,IPresentationRecordedMetadataImportFence fence,PresentationRecordedMetadata metadata,WorkerPinnedFile bySymbol,CancellationToken token)
 {
  var(a,b)=ReadOriginals(metadata,bySymbol);await PutAsync(ReadContract,InsertContract,[metadata.Contract],a).ConfigureAwait(false);
  await PutAsync(ReadBySymbol,InsertBySymbol,[metadata.Definition.Symbol,metadata.Definition.Rollover,metadata.Definition.OnTheRun,metadata.Definition.LastTradeDate],b).ConfigureAwait(false);
  return new(metadata.DefinitionRawSource,bySymbol,metadata.Contract,WorkerV2Files.Hash(Encoding.UTF8.GetBytes(a)),WorkerV2Files.Hash(Encoding.UTF8.GetBytes(b)));
  async Task PutAsync(string read,string insert,object?[] parameters,string original)
  {
   var rows=await RowsAsync().ConfigureAwait(false);if(rows.Count==0){fence.Require();token.ThrowIfCancellationRequested();if(await actualControllerTransaction.ExecuteAsync(insert,[original],token).ConfigureAwait(false)!=1)throw new InvalidDataException("PRESENTATION.METADATA.EXACT_ONE_IMPORT_REQUIRED");fence.Require();token.ThrowIfCancellationRequested();rows=await RowsAsync().ConfigureAwait(false);}
   if(rows.Count!=1)throw new InvalidDataException("PRESENTATION.METADATA.EXACT_ONE_READBACK_REQUIRED");using var expected=JsonDocument.Parse(original);using var actual=JsonDocument.Parse(rows[0]);if(!JsonElement.DeepEquals(expected.RootElement,actual.RootElement))throw new InvalidDataException("PRESENTATION.METADATA.ORIGINAL_ROW_CONFLICT");
   async Task<IReadOnlyList<string>> RowsAsync(){fence.Require();token.ThrowIfCancellationRequested();var result=await actualControllerTransaction.QueryAsync(read,parameters,r=>r.IsDBNull(0)?throw new InvalidDataException("PRESENTATION.METADATA.ROW_BOUND_BEFORE_MATERIALIZATION"):r.GetString(0),token).ConfigureAwait(false);fence.Require();token.ThrowIfCancellationRequested();return result;}
  }
 }
}
