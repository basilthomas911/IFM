using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
public sealed class WorkerProgressGate
{
 WorkerSupervisionProgress? last;
 public static void RequireSubject(WorkerSupervisionProgress value,ControlAttempt attempt,long epoch)
 {
  if(value.Version!=1||value.RunId!=attempt.RunId||value.Generation!=attempt.Generation||value.WorkerToken!=attempt.WorkerIdentity?.WorkerToken||value.ControllerEpoch!=epoch||value.Revision<=0||value.Phase.Length is <1 or >128||value.Phase.Any(char.IsControl))throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_SUBJECT");
  if(value.Cut is{} cut&&(cut.BusinessUtc.Offset!=TimeSpan.Zero||cut.FrameSequence<0||cut.LastSourceOrdinal<0||cut.Sources is null||cut.Sources.Length>512||cut.Sources.Any(s=>s.SourceId.Length is <1 or >256||s.Ordinal<0)||cut.Sources.Select(s=>s.SourceId).Distinct(StringComparer.Ordinal).Count()!=cut.Sources.Length||cut.LastSourceId is{} source&&!cut.Sources.Any(s=>s.SourceId==source&&s.Ordinal==cut.LastSourceOrdinal)))throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_CUT");
 }
 public bool Observe(WorkerSupervisionProgress value,ControlAttempt attempt,long epoch)
 {
  RequireSubject(value,attempt,epoch);
  if(last is{} prior){if(value.Revision<prior.Revision)throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_REGRESSION");if(value.Revision==prior.Revision){if(JsonSerializer.Serialize(value,WorkerV2Files.Json)!=JsonSerializer.Serialize(prior,WorkerV2Files.Json))throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_REVISION_REUSED");return false;}if(prior.Cut is{} old&&(value.Cut is not{} next||next.BusinessUtc<old.BusinessUtc||next.FrameSequence<old.FrameSequence||next.NativeAcknowledgedSequence<old.NativeAcknowledgedSequence||old.Sources.Any(s=>!next.Sources.Any(n=>n.SourceId==s.SourceId&&n.Ordinal>=s.Ordinal))))throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_REGRESSION");}
  var meaningful=value.Cut is{} current&&(last?.Cut is not{} previous?current.FrameSequence>0||current.NativeAcknowledgedSequence>0:current.FrameSequence>previous.FrameSequence||current.NativeAcknowledgedSequence>previous.NativeAcknowledgedSequence);last=value;return meaningful;
 }
}

