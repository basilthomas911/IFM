using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeNormalRoot;
public sealed record NativeCommittedHistoryImport(int Sessions,long OriginalRows,long ActualHistoryRevision,string? VerifiedNeutralFeaturesSha256,string SourceDisposition);
internal static class NativeSourceHistoryImport
{
 internal static async Task<NativeCommittedHistoryImport> ImportAsync(IServiceProvider provider,NativeSourceArchiveImportReader reader,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalBarrier.Work frame,AttemptSupervisor owner,CancellationToken token)
 {
  if(clock.ReplayFrameId!=frame.FrameId||clock.Identity!=barrier.Identity)throw new InvalidDataException("SOURCE_ROOT.HISTORY_EXACT_REPLAY_FRAME_REQUIRED");owner.RequireAdmission();var authority=reader.Authority;var pin=authority.Manifest;
  using var admitted=NormalEffectAccess.OpenPinnedRead("owned-file",pin.Path);await using var file=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
  if(file.Length!=pin.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(file,token))!=pin.Sha256)throw new InvalidDataException("SOURCE_ROOT.HISTORY_MANIFEST_PIN_CHANGED");file.Position=0;
  using var manifest=await JsonDocument.ParseAsync(file,cancellationToken:token);var root=manifest.RootElement;
  if(root.GetProperty("Version").GetString()!="ES.Daily.LocalArchiveManifest.v1"||!root.GetProperty("HistoricalOnly").GetBoolean()||root.GetProperty("NetworkAccess").GetBoolean())throw new InvalidDataException("SOURCE_ROOT.HISTORY_OFFLINE_ORIGINALS_REQUIRED");
  var rows=root.GetProperty("Entries").EnumerateArray().Select(e=>new{Key=e.GetProperty("Key").GetString()!,Date=DateOnly.ParseExact(e.GetProperty("Date").GetString()!,"yyyy-MM-dd",CultureInfo.InvariantCulture),Contract=e.GetProperty("Contract").GetString()!}).OrderBy(e=>e.Date).ToArray();
  if(rows.Length is <1||rows.Length>authority.MaximumSessions||rows.Select(e=>e.Key).Distinct().Count()!=rows.Length||rows.Select(e=>e.Date).Distinct().Count()!=rows.Length||rows.Any(e=>e.Date>=authority.TargetValueDate))throw new InvalidDataException("SOURCE_ROOT.HISTORY_ORIGINAL_ROSTER_INVALID");
  var actors=provider.GetRequiredService<IActorService>();var source=provider.GetRequiredService<EsDailySourceReadStore>();
  var id=new EsDailySessionEntityId(authority.ScopeId,rows[0].Date,rows[0].Contract,"RawWithInitialBarCalibration.v1").HistoryId;
  if(await source.HistoryAsync(id,token) is not null)throw new InvalidDataException("SOURCE_ROOT.HISTORY_IMPORT_REQUIRES_FRESH_SOURCE_STATE");
  foreach(var row in rows){
   var session=new EsDailySessionEntityId(authority.ScopeId,row.Date,row.Contract,"RawWithInitialBarCalibration.v1");
   var command=new ImportEsDailyArchiveSessionCommand{CommandId=Guid.NewGuid(),EntityId=session,ManifestSha256=authority.Manifest.Sha256,EntryKey=row.Key,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ImportEsDailyArchiveSessionCommand.Verb,session.Format())};
   var reply=await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command,token);if(!reply.Success)throw new InvalidDataException("SOURCE_ROOT.HISTORY_NORMAL_IMPORT_REJECTED:"+reply.ErrorCode);
  }
  await barrier.WaitForChildrenAsync(frame,token);
  var history=await source.HistoryAsync(id,token)??throw new InvalidDataException("SOURCE_ROOT.HISTORY_COMMITTED_OWNER_NOT_OBSERVED");
  if(history.Sessions.Length!=rows.Length||!history.Sessions.Select(e=>e.Date).Order().SequenceEqual(rows.Select(e=>e.Date))||history.Sessions.Any(e=>e.CompletionEventId==Guid.Empty||e.CompletionEventLogId<=0||e.CompletionStreamVersion<=0))throw new InvalidDataException("SOURCE_ROOT.HISTORY_GENUINE_COMPLETION_ROSTER_REQUIRED");
  return new(rows.Length,history.Sessions.Sum(e=>e.SourceOrdinal),history.Revision,reader.VerifyImported(history),reader.Usage is null?"OriginalNormalCalculationThenActualCommit":"StrictNeutralHistoryReuseThenActualCommit");
 }
}
