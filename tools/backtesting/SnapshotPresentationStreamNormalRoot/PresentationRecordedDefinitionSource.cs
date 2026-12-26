using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
public static class PresentationRecordedDefinitionSource
{
 public static FuturesContractV3ReadModel Decode(ReadOnlyMemory<byte> actualReadonlySource)
 {
  if(actualReadonlySource.Length is <1 or >33554432)throw new InvalidDataException("PRESENTATION.STREAM.DEFINITION_ORIGINAL_BYTE_BOUND");
  TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.RejectDuplicateProperties(actualReadonlySource.Span);using var d=JsonDocument.Parse(actualReadonlySource);var rows=d.RootElement.GetProperty("Tables").GetProperty("ActualNativeFuturesContractRows");if(rows.GetArrayLength()!=1)throw new InvalidDataException("PRESENTATION.STREAM.EXACT_NATIVE_DEFINITION_ROW_REQUIRED");var r=rows[0];
  var hex=r.GetProperty("referencepayload").GetString();if(hex is null||!hex.StartsWith("\\x",StringComparison.Ordinal)||hex.Length>262146)throw new InvalidDataException("PRESENTATION.STREAM.BOUNDED_ORIGINAL_REFERENCE_PAYLOAD_REQUIRED");var bytes=Convert.FromHexString(hex.AsSpan(2));
  var original=new FuturesContractV3ReadModel(contractId:r.GetProperty("contractid").GetString()!,description:r.GetProperty("description").GetString()!,symbol:r.GetProperty("symbol").GetString()!,localSymbol:r.GetProperty("localsymbol").GetString()!,securityType:r.GetProperty("securitytype").GetString()!,currency:r.GetProperty("currency").GetString()!,exchange:r.GetProperty("exchange").GetString()!,multiplier:r.GetProperty("multiplier").GetString()!,lastTradeDate:DateOnly.ParseExact(r.GetProperty("lasttradedate").GetString()!,"yyyy-MM-dd"),onTheRun:r.GetProperty("ontherun").GetBoolean(),rollover:r.GetProperty("rollover").GetBoolean());
  // The production codec verifies payload↔legacy-column identity. No field is synthesized or corrected.
  return ReferencePayloadCodec.ReadFuture(bytes,original);
 }
}
