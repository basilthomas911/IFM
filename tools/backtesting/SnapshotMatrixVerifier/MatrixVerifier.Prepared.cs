using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotMatrixVerifier;
public static partial class MatrixVerifier
{
 static void VerifyPrepared(MatrixVerificationInput input,Action<bool,string> require)
 {
  var expected=input.Expected;require(input.PreparedEnvelopes.Length==expected.Prepared.Length&&input.PreparedEnvelopes.Length<=128,"COLLECTOR.EXACT_COUNT");var seen=new HashSet<(string,object)>();
  foreach(var bytes in input.PreparedEnvelopes){try{
   var envelope=EsDailySnapshotRiskInputCodec.Decode(bytes);var key=(envelope.Snapshot.Identity.GroupId,envelope.Snapshot.Identity.StrategyCode);require(seen.Add((key.GroupId,key.StrategyCode)),"COLLECTOR.DUPLICATE");var wanted=expected.Prepared.Where(p=>(p.GroupId,p.Target)==key).ToArray();if(wanted.Length!=1){require(false,"COLLECTOR.UNEXPECTED");continue;}
   var actual=input.Actual.Evaluations.Single(v=>v.EvaluationId==envelope.EvaluationId);require(envelope.ActualResults.Select(Hash).SequenceEqual(actual.Operators.Select(Hash)),"COLLECTOR.ACTUAL_CANONICAL_RESULTS");var candidate=EsDailyComposedCandidateCodec.Read(envelope.ActualResults[3]);var risk=EsDailySnapshotRiskProposalCodec.Read(envelope.ActualResults[4]);require(candidate.OrderDirection==wanted[0].Direction&&candidate.MaximumUnits==wanted[0].Units&&risk.Sizing.StrategyUnits==wanted[0].Units&&candidate.BrokerLegLimitPrice==wanted[0].BrokerLimit&&!risk.SuppliesFinancialAuthority,"COLLECTOR.INDEPENDENT_ECONOMICS");
  }catch(Exception error)when(error is InvalidDataException or InvalidOperationException or ArgumentException){require(false,"COLLECTOR.INVALID."+error.GetType().Name);}}
  require(input.Physical["CollectorBytes"]?.GetValue<long>()==input.PreparedEnvelopes.Sum(p=>(long)p.Length),"COLLECTOR.ACTUAL_BYTES");
 }
}
