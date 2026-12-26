using TomasAI.IFM.Application.Backtesting.Research.Runner;
using System.Collections.Immutable;
using System.Text.Json;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed record ResearchAuthenticDefinition(FuturesContractV3ReadModel Definition,long AvailableNs,string AvailableNsProvenance);
/// <summary>One pinned historical read. No discovery, expiry inference, publication, database or live metadata call.</summary>
public sealed class ResearchAuthenticDefinitions {
 public const string ReviewedSha="3a8618485321fffeb0a8ccdb4c5d30c86ecb8ab9edf1ca2c983c997dc6a2b444";
 readonly ImmutableDictionary<string,ResearchAuthenticDefinition> definitions;
 public ResearchPinnedInput Pin{get;}
 public ResearchAuthenticDefinitions(ResearchPinnedInput pin,IEnumerable<string> expectedContracts){
  Pin=pin;if(pin.Sha256!=ReviewedSha)throw new InvalidDataException("Exact reviewed authentic V3 supplement required.");using var doc=JsonDocument.Parse(ResearchCorpusScope.ReadPinned(pin,16777216));var root=doc.RootElement;if(root.GetProperty("Version").GetInt32()!=1||root.GetProperty("Contract").GetString()!="ResearchAuthenticFuturesDefinitions.v1"||root.GetProperty("OriginalLiveCatalogPublicationReceiptProvided").GetBoolean())throw new InvalidDataException("Authentic definition source/model distinction required.");
  var builder=ImmutableDictionary.CreateBuilder<string,ResearchAuthenticDefinition>(StringComparer.Ordinal);var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
  foreach(var row in root.GetProperty("Rows").EnumerateArray()){var id=row.GetProperty("ContractId").GetString()!;var value=row.GetProperty("Definition").Deserialize<FuturesContractV3ReadModel>(options)??throw new InvalidDataException("Exact owning V3 definition required.");var available=row.GetProperty("AvailableNs").GetInt64();var reason=row.GetProperty("AvailableNsProvenance").GetString()!;if(value.ContractId!=id||available<=0||available!=row.GetProperty("ProviderReceivedNs").GetInt64()||string.IsNullOrWhiteSpace(reason)||!builder.TryAdd(id,new(value,available,reason)))throw new InvalidDataException("Exact unique definition identity and modeled availability required.");}
  definitions=builder.ToImmutable();if(!definitions.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedContracts.Distinct(StringComparer.Ordinal)))throw new InvalidDataException("Authentic definitions must cover the exact declared corpus contracts.");
 }
 public ResearchAuthenticDefinition For(string contract,long firstSourceNs){var value=definitions[contract];if(value.AvailableNs>firstSourceNs)throw new InvalidDataException("Definition availability must precede the original source prefix.");return value;}
 public ResearchPolicyProjection Apply(ResearchPolicyProjection policy,string contract,long firstSourceNs){var value=For(contract,firstSourceNs);return policy with{Publication=policy.Publication with{Targets=policy.Publication.Targets.ToImmutableDictionary(p=>p.Key,p=>{var target=EsDailySnapshotFutureDefinitionProjection.Apply(p.Value,contract,value.Definition,value.AvailableNs);var provenance=new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>("supplementSha256",new EsDailyCanonicalValue.String(Pin.Sha256)),KeyValuePair.Create<string,EsDailyCanonicalValue>("availabilityProvenance",new EsDailyCanonicalValue.String(value.AvailableNsProvenance)),KeyValuePair.Create<string,EsDailyCanonicalValue>("availableNs",new EsDailyCanonicalValue.Integer(value.AvailableNs.ToString(System.Globalization.CultureInfo.InvariantCulture))),KeyValuePair.Create<string,EsDailyCanonicalValue>("observedLiveCatalogPublication",new EsDailyCanonicalValue.Boolean(false))]);return target with{Extensions=target.Extensions.SetItem("Research.AuthenticDefinitionAvailability.v1",provenance)};})}};}
}


