using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotNativeNormalRoot;
public sealed record NativeOriginalHistoryAuthority(WorkerPinnedFile Manifest,Guid ScopeId,DateOnly TargetValueDate,int MaximumSessions,WorkerPinnedFile? PreparedHistory);
/// <summary>Closed source-profile authorization over the unchanged normal original calculator and
/// strict neutral fixture. Ordinary ImportArchive/history actors own all actual completion receipts.</summary>
public sealed class NativeSourceArchiveImportReader:IEsDailyArchiveImportReader
{
 readonly NativeOriginalHistoryAuthority authority;readonly AttemptSupervisor owner;readonly ReplayTimeProvider clock;readonly IMarketSessionCalendar calendar;readonly Lazy<EsDailyPreparedHistoryFixture?> prepared;
 public NativeSourceArchiveImportReader(NativeOriginalHistoryAuthority authority,AttemptSupervisor owner,ReplayTimeProvider clock,IMarketSessionCalendar calendar)
 {
  if(authority.ScopeId==Guid.Empty||authority.TargetValueDate==default||authority.MaximumSessions is <1 or >250||authority.Manifest.Bytes is <1 or >33554432)throw new InvalidDataException("SOURCE_ROOT.HISTORY_EXPLICIT_BOUNDED_AUTHORITY");
  if(clock.Identity.RunId!=owner.Identity.RunId||clock.Identity.Generation!=owner.Identity.Generation)throw new InvalidDataException("SOURCE_ROOT.HISTORY_ORIGINAL_CLOCK_OWNER");
  this.authority=authority;this.owner=owner;this.clock=clock;this.calendar=calendar;
  prepared=new(()=>{if(authority.PreparedHistory is not{} pin)return null;using var lease=NormalEffectAccess.OpenPinnedRead("owned-file",pin.Path);return EsDailyPreparedHistoryFixture.Load(pin.Path,pin.Bytes,pin.Sha256,authority.Manifest.Sha256,authority.TargetValueDate);});
 }
 public async Task<EsDailyArchiveImportResult> ReadAsync(ImportEsDailyArchiveSessionCommand command,CancellationToken token)
 {
  owner.RequireAdmission();token.ThrowIfCancellationRequested();
  if(clock.ReplayFrameId is null||calendar.GetValueDate(clock.GetUtcNow())!=authority.TargetValueDate||command.EntityId.ScopeId!=authority.ScopeId||command.ManifestSha256!=authority.Manifest.Sha256||command.ExistingSessionRevision is not null)throw new InvalidDataException("SOURCE_ROOT.HISTORY_EXACT_OWNED_IMPORT_PHASE");
  var pin=authority.Manifest;using var manifestAuthority=NormalEffectAccess.OpenPinnedRead("owned-file",pin.Path);await using var input=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
  if(input.Length!=pin.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(input,token))!=pin.Sha256)throw new InvalidDataException("SOURCE_ROOT.HISTORY_MANIFEST_PIN_CHANGED");input.Position=0;
  using var manifest=await JsonDocument.ParseAsync(input,cancellationToken:token);var root=manifest.RootElement;
  if(root.GetProperty("Version").GetString()!="ES.Daily.LocalArchiveManifest.v1"||!root.GetProperty("HistoricalOnly").GetBoolean()||root.GetProperty("NetworkAccess").GetBoolean())throw new InvalidDataException("SOURCE_ROOT.HISTORY_OFFLINE_ORIGINALS_REQUIRED");
  var entries=root.GetProperty("Entries").EnumerateArray().ToArray();if(entries.Length is <1||entries.Length>authority.MaximumSessions)throw new InvalidDataException("SOURCE_ROOT.HISTORY_SESSION_BOUND");
  var row=entries.Single(e=>e.GetProperty("Key").GetString()==command.EntryKey);var date=DateOnly.ParseExact(row.GetProperty("Date").GetString()!,"yyyy-MM-dd",CultureInfo.InvariantCulture);
  if(date>=authority.TargetValueDate||date!=command.EntityId.Date||command.EntityId.Contract!=row.GetProperty("Contract").GetString()||command.EntityId.SourceLineage!="RawWithInitialBarCalibration.v1"||!calendar.IsTradingDate(date)||calendar.GetSession(date).EndUtc>clock.GetUtcNow())throw new InvalidDataException("SOURCE_ROOT.HISTORY_CLOSED_ORIGINAL_DATE_REQUIRED");
  using var rawAuthority=NormalEffectAccess.OpenPinnedRead("owned-file",row.GetProperty("TradesPath").GetString()!);using var seedAuthority=NormalEffectAccess.OpenPinnedRead("owned-file",row.GetProperty("WarmupPath").GetString()!);
  return prepared.Value is{} cached?cached.Read(command,row,calendar):await EsDailyArchiveImportReader.CalculateEntryAsync(row,command.EntityId,command.ManifestSha256,calendar,token).ConfigureAwait(false);
 }
 public NativeOriginalHistoryAuthority Authority=>authority;
 public string? VerifyImported(EsDailyHistoryDefinition history)=>prepared.IsValueCreated?prepared.Value?.VerifyImported(history):null;
 public EsDailyPreparedHistoryUsage? Usage=>prepared.IsValueCreated?prepared.Value?.Usage:null;
}
