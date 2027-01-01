using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Physical response deadline never cancels/retries the already-owned broker operation.</summary>
public static class EsDailyBrokerResponseWait
{
 public static async ValueTask<EsDailySubmissionResult> WaitAsync(Task<EsDailySubmissionResult> materialResponse,
  TimeSpan responseDeadline,Func<EsDailySubmissionResult> onTimeout)
 {
  ArgumentNullException.ThrowIfNull(materialResponse);ArgumentNullException.ThrowIfNull(onTimeout);
  if(responseDeadline<=TimeSpan.Zero || responseDeadline==Timeout.InfiniteTimeSpan)
   throw new ArgumentOutOfRangeException(nameof(responseDeadline));
  try{return await materialResponse.WaitAsync(responseDeadline).ConfigureAwait(false);}
  catch(TimeoutException){if(materialResponse.IsCompleted)return await materialResponse.ConfigureAwait(false);return onTimeout();}
 }
}
