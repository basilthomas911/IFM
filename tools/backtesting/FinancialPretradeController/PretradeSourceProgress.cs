using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeController;
public sealed record PretradeSourceProgress(int Version,WorkerSupervisionProgress Progress,Guid ActualFrameId,WorkerProcessIdentity Actual,WorkerPinnedFile CompletedSourceFrame,bool CausalFrameCompleted);
/// <summary>Observational progress from the exact child after actual ACK, lease release and root completion; never trading authority.</summary>
public static class PretradeSourceProgressRules
{
 public static void Require(PretradeSourceProgress value,Guid run,long generation,Guid worker,long epoch,WorkerProcessIdentity actual,string mutableRoot)
  =>Require(value,run,generation,worker,epoch,actual,mutableRoot,false);
 public static void Require(PretradeSourceProgress value,Guid run,long generation,Guid worker,long epoch,WorkerProcessIdentity actual,string mutableRoot,bool allowFinancialLifecycle)
 {
  var p=value.Progress;var cut=p.Cut;
  if(value.Version!=1||!value.CausalFrameCompleted||value.Actual!=actual||p.Version!=1||p.RunId!=run||p.Generation!=generation||p.WorkerToken!=worker||p.ControllerEpoch!=epoch||!(p.Phase==TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor.FixturePreparationPhase||allowFinancialLifecycle&&p.Phase=="FinancialLifecycle")||cut is null||cut.FrameSequence<1||p.Revision!=cut.FrameSequence||cut.LastSourceId!="ES.MBP10"||cut.LastSourceOrdinal<1||cut.NativeAcknowledgedSequence<1||cut.LastFrameKind!=(p.Phase==TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor.FixturePreparationPhase?"PreparedNativeInput":"ActualFinancialSourceBoundary")||cut.Sources.Length!=1||cut.Sources[0].SourceId!=cut.LastSourceId||cut.Sources[0].Ordinal!=cut.LastSourceOrdinal||cut.BusinessUtc.Offset!=TimeSpan.Zero||value.ActualFrameId!=FrameId(run,generation,cut.FrameSequence))throw new InvalidDataException("PRETRADE.PROGRESS.ACTUAL_COMPLETED_SOURCE_REQUIRED");
  var expected=Path.GetFullPath(Path.Combine(mutableRoot,"aggregate-publications","actual-completed-source-frame-"+value.ActualFrameId.ToString("N")+".json"));
  if(Path.GetFullPath(value.CompletedSourceFrame.Path)!=expected||value.CompletedSourceFrame.Bytes is <2 or >8388608)throw new InvalidDataException("PRETRADE.PROGRESS.ORIGINAL_COMPLETION_PATH_REQUIRED");
  WorkerV2Files.Verify(value.CompletedSourceFrame);using var json=JsonDocument.Parse(WorkerV2Files.Read(expected,8388608));var root=json.RootElement;var ack=root.GetProperty("ActualNativeAcknowledgement");var ns=ack.GetProperty("AvailableNs").GetInt64();var sourceFrame=ack.GetProperty("ActualSourceReplayFrameId");var declared=sourceFrame.ValueKind!=JsonValueKind.Null;var commands=root.GetProperty("ActualJournalSourceCommands").GetInt32();
  if(root.GetProperty("Version").GetInt32()!=3||root.GetProperty("ActualFrameId").GetGuid()!=value.ActualFrameId||!root.GetProperty("InputAcknowledgementObserved").GetBoolean()||!root.GetProperty("OriginalFrameLeaseReleased").GetBoolean()||root.GetProperty("OriginalRawOrdinal").GetInt64()!=cut.LastSourceOrdinal||ack.GetProperty("OriginalRawOrdinal").GetUInt64()!=(ulong)cut.LastSourceOrdinal||ack.GetProperty("ActualApplySequence").GetUInt64()!=cut.NativeAcknowledgedSequence||ns<1||DateTimeOffset.UnixEpoch.AddTicks(checked(ns/100+(ns%100==0?0:1)))!=cut.BusinessUtc||root.GetProperty("SourceFrameIdDeclared").GetBoolean()!=declared||(declared&&sourceFrame.GetGuid()!=value.ActualFrameId)||commands<0||((commands>0||ack.GetProperty("OriginalAssociations").GetArrayLength()>0)&&!declared))throw new InvalidDataException("PRETRADE.PROGRESS.UNACKNOWLEDGED_OR_FOREIGN_SOURCE");
 }
 public static Guid FrameId(Guid run,long generation,long sequence)
 {
  var text="IFM.Replay.CausalFrame.v1:"+run.ToString("N")+":"+generation.ToString(CultureInfo.InvariantCulture)+":"+sequence.ToString(CultureInfo.InvariantCulture);var hash=SHA256.HashData(Encoding.UTF8.GetBytes(text));hash[6]=(byte)((hash[6]&15)|128);hash[8]=(byte)((hash[8]&63)|128);return new Guid(hash.AsSpan(0,16),bigEndian:true);
 }
}
