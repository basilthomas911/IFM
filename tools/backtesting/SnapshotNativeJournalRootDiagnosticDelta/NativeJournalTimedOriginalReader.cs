using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotNativeJournalRoot;
sealed class NativeJournalTimedOriginalReader(IEsDailyBoundedOriginalJournalReader actual,ReplayStageTimings timings):IEsDailyBoundedOriginalJournalReader
{
 public EsDailyJournalReadLimits Limits=>actual.Limits;
 public async Task<long> HeadAsync(string stream,CancellationToken token)
 {using var timer=timings.BeginOwner(timings.RegisterOwner("ActualSqlOriginalHead"));var result=await actual.HeadAsync(stream,token);timer.Succeed();return result;}
 public async Task<EsDailyBoundedSourcePage> ReadAsync(string stream,long after,long through,CancellationToken token)
 {using var timer=timings.BeginOwner(timings.RegisterOwner("ActualSqlOriginalPage"));var result=await actual.ReadAsync(stream,after,through,token);timer.Succeed();return result;}
}
