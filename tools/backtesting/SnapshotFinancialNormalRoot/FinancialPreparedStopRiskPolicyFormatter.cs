using MessagePack;
using MessagePack.Formatters;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Candidate body property encoding only; the normal policy contract/default serializer is unchanged.</summary>
public sealed class FinancialPreparedStopRiskPolicyFormatter:IMessagePackFormatter<EsDailyStopRiskPolicy?>
{
 public void Serialize(ref MessagePackWriter writer,EsDailyStopRiskPolicy? value,MessagePackSerializerOptions options)
 {
  if(value is null){writer.WriteNil();return;}value.Validate();writer.WriteArrayHeader(4);writer.Write(value.Version);
  options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer,value.PerTradeRiskFraction,options);
  options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer,value.RoundTripCommissionUsd,options);writer.Write(value.ExecutionAllowanceTicks);
 }
 public EsDailyStopRiskPolicy? Deserialize(ref MessagePackReader reader,MessagePackSerializerOptions options)
 {
  if(reader.TryReadNil())return null;if(reader.ReadArrayHeader()!=4)throw new MessagePackSerializationException("FINANCIAL.PREPARED_DEPLOYMENT.STOP_POLICY_ENCODING");
  var value=new EsDailyStopRiskPolicy(reader.ReadInt32(),options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader,options),options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader,options),reader.ReadInt32());value.Validate();return value;
 }
}
