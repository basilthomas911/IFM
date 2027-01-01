using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Projection of the exact owning definition, not a derived date or an expiry estimate.</summary>
public static class EsDailySnapshotFutureDefinitionProjection
{
 public static EsDailySnapshotAuxiliaryTarget Apply(EsDailySnapshotAuxiliaryTarget target,
  string exactContract,FuturesContractV3ReadModel definition,long availableNs)
 {
  if(target.Configuration is not {Status:EsDailyFieldStatus.Present,Value:{} configuration} configured)return target;
  // Same qualified-reference fields as WorkflowCompositionInputCache. The pricing owner additionally
  // requires UTC. ReviewState is preserved as evidence, not replaced by an invented approval.
  var qualified=definition.ContractId==exactContract&&definition.SchemaVersion>=1&&definition.Symbol=="ES"&&
   definition.Dataset=="GLBX.MDP3"&&definition.MultiplierValue is >0&&definition.TickSize is >0&&
   definition.DefinitionDigest is {Length:64}&&definition.LastTradingUtc is {} last&&last.Offset==TimeSpan.Zero;
  var receipt=new EsDailySourceReceipt{SourceId=Text(definition.ContractId),SourceVersion=Text(definition.SchemaVersion.ToString(CultureInfo.InvariantCulture)),
   PayloadSha256=Text(Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(definition)))),
   AvailableNs=Number(availableNs),ClockDomain=Text("UTC")};
  EsDailyField<EsDailyNumber> expiry=EsDailyField<EsDailyNumber>.Missing("Exact qualified UTC LastTradingUtc unavailable; LastTradeDate and ExpirationUtc are not substitutes.");
  if(qualified){try{expiry=Number(checked((definition.LastTradingUtc!.Value.UtcTicks-DateTime.UnixEpoch.Ticks)*100)) with{SourceReceipt=receipt};}
   catch(OverflowException){expiry=new(){Status=EsDailyFieldStatus.SourceFault,Reason="LastTradingUtc cannot be represented as nanoseconds.",SourceReceipt=receipt};}}
  var original=configuration.ConstructionSettings;
  var settings=(original.Value??new()) with{Items=(original.Value?.Items??[]).Where(x=>x.Name!="ContractLastTradingNs").Append(new("ContractLastTradingNs",expiry)).ToImmutableArray()};
  var updated=configuration with{ConstructionSettings=original with{Value=settings,Status=EsDailyFieldStatus.Present}};
  var metadata=EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(new{
   definition.ContractId,definition.SchemaVersion,definition.ReviewState,definition.DefinitionDigest,
   definition.DefinitionTimestampUtc,definition.RawDefinitionReference,definition.EvidenceId,
   definition.CalendarVersion,definition.MappingVersion,definition.LastTradingUtc,availableNs,
   qualification="WorkflowCompositionInputCache.QualifiedFuture + pricing UTC",receipt
  },EsDailySnapshotJson.CreateOptions()));
  return target with{Configuration=configured with{Value=updated},Extensions=target.Extensions.SetItem("ES.Daily.FutureDefinition.v1",metadata)};
 }
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Number(long value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","ExactFutureDefinition.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
}
