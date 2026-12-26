using System.Text.Json;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace Ifm.SnapshotFinancialAggregateAdapter;
public sealed record FinancialStartupFrameEvidence(string Contract,string Phase,Guid ActualFrameId,long ActualFrameSequence,
 ReplayPendingWorkSnapshot Pending,FinancialCausalWorkRegistry.Usage Usage,JsonElement ActualOwnership,bool FinancialAuthorityInferred)
{
 public static FinancialStartupFrameEvidence Capture(string phase,FinancialCausalBarrier.Work actualFrame,
  FinancialCausalWorkRegistry originalWork,JsonElement actualOwnership)
  =>new("FinancialActualStartupFrameEvidence.v1",phase,actualFrame.FrameId,actualFrame.FrameSequence,
   originalWork.CapturePendingWork(16),originalWork.CaptureUsage(),actualOwnership,false);
}
