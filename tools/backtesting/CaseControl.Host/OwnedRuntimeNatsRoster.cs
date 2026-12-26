using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
/// <summary>Accept only the controller-package selected compiled roster. HTTP/config cannot add permissions.</summary>
public static class OwnedRuntimeNatsRoster
{
 public static OwnedRuntimeNatsContract[] Verify(byte[] bytes,WorkerPinnedFile producer,OwnedRuntimeNatsContract[]? configured)
 {
  WorkerV2Files.RejectDuplicateProperties(bytes);using var document=JsonDocument.Parse(bytes);var r=document.RootElement;
  if(r.GetProperty("Schema").GetString()!="IFM.NormalCompiledNatsRoster.v1"||r.GetProperty("Workload").GetString()!="DailyFutures.v1"||r.GetProperty("OptionsSelected").GetBoolean()||r.GetProperty("ContractScope").GetString()!="KnownNormalRegisteredContracts_ConditionalActorsNotUsageCounts")throw new InvalidDataException("RESOURCE.HOST.ROSTER_SCOPE");
  // ActorSupervisor.StartConsumersAsync passes default consumerName. BacktestingNatsOptions has no durable override.
  // QueueGroup is deliberately not a durable consumer identity.
  if(r.GetProperty("ServiceConsumerName").GetString()!=""||r.GetProperty("UnresolvedContractTypes").GetArrayLength()!=0||r.GetProperty("UnresolvedProjectorTypes").GetArrayLength()!=0)throw new InvalidDataException("RESOURCE.HOST.ROSTER_NORMAL_CONSUMER");
  var inputs=r.GetProperty("Inputs").EnumerateArray().ToArray();
  if(!inputs.Any(i=>Path.GetFileName(i.GetProperty("Path").GetString())=="TomasAI.IFM.Framework.Messaging.Nats.dll"&&i.GetProperty("Sha256").GetString()==producer.Sha256&&i.GetProperty("Bytes").GetInt64()==producer.Bytes))throw new InvalidDataException("RESOURCE.HOST.ROSTER_PRODUCER");
  var contracts=r.GetProperty("Contracts").Deserialize<OwnedRuntimeNatsContract[]>(new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("RESOURCE.HOST.ROSTER_CONTRACTS");
  static OwnedRuntimeNatsContract[] Ordered(OwnedRuntimeNatsContract[] c)=>c.OrderBy(v=>v.Operation,StringComparer.Ordinal).ThenBy(v=>v.Pattern,StringComparer.Ordinal).ToArray();
  if(contracts.Length is <1 or >4096||contracts.Distinct().Count()!=contracts.Length||configured is null||configured.Length!=contracts.Length||!Ordered(contracts).SequenceEqual(Ordered(configured)))throw new InvalidDataException("RESOURCE.HOST.ROSTER_CONFIGURATION_MISMATCH");
  return contracts;
 }
}
