namespace Ifm.SnapshotFinancialNormalRoot;
internal sealed record FinancialBrokerObservationStartupStatus(string? FirstFailure,string? LastFailure,string[] DistinctFailures,
 int AdditionalFailureTransitions,bool AccountHealthy,long ConfirmedSnapshots);
/// <summary>Bounded technical startup evidence; no account readiness or financial authority is inferred.</summary>
internal sealed class FinancialBrokerObservationStartupDiagnostics
{
 readonly List<string> distinct=[];string? first,last;int additional;
 internal bool Observe(string? failure)
 {
  if(string.IsNullOrEmpty(failure))return false;
  var bounded=failure.Length>1024?failure[..1024]:failure;
  if(bounded==last)return false;
  last=bounded;var initial=first is null;first??=bounded;
  if(!distinct.Contains(bounded,StringComparer.Ordinal)){if(distinct.Count<8)distinct.Add(bounded);else additional++;}
  return initial;
 }
 internal FinancialBrokerObservationStartupStatus Capture(bool healthy,long confirmed)=>new(first,last,distinct.ToArray(),additional,healthy,confirmed);
}

