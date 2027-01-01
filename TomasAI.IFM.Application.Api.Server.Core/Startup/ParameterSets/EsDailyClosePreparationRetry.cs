using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Only explicit pre-admission outcomes can retry exit preparation. Never retry a broker ambiguity.</summary>
public static class EsDailyClosePreparationRetry
{
 public static bool IsKnownNoEffect(EsDailySubmissionResult r)=>r.IntentId==Guid.Empty && r.BrokerOrderId.Length==0 && !r.HistoryCommitted &&
  (r is{Outcome:"BusyDropped",Category:"BusyDropped"} || r is{Outcome:"Rejected",Category:"MatchedPositionRequired" or "NotReady"});
}
