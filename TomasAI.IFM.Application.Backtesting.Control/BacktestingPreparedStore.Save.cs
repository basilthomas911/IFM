using System.Collections.Immutable;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedStore
{
 async Task<BacktestingPreparedStoreSelection> SaveCompletedCoreAsync(long expectedSelectionVersion,BacktestingPreparedSavedConfiguration configuration,ImmutableArray<BacktestingPreparedSessionPayload> newPayloads,CancellationToken token=default)
 {
  RequireSaved(configuration);var supplied=newPayloads.IsDefault?[]:newPayloads;
  var payloads=supplied.Select(p=>{BacktestingPreparedConfigurationValidation.Payload(p,configuration.Definition);var bytes=BacktestingPreparedPayloadEncoding.Encode(p);return(Payload:p,Bytes:bytes,Sha:Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));}).ToArray();
  if(payloads.Select(x=>x.Sha).Distinct().Count()!=payloads.Length||payloads.Any(p=>!configuration.Sessions.Any(r=>r.SessionDate==p.Payload.SessionDate&&r.PayloadSha256==p.Sha)))throw Failure(400,"BACKTEST.SETUP.PAYLOAD_NOT_REFERENCED");
  await using var c=await source.OpenConnectionAsync(token);await using var t=await c.BeginTransactionAsync(token);await LockAsync(c,t,token);
  var current=await ReadSelectedAsync(c,t,token);RequireExpected(expectedSelectionVersion,current);
  var prior=await ReadConfigurationAsync(c,t,configuration.Definition.ProfileId,configuration.Definition.Revision,token);
  if(prior is not null&&!SamePreparedDefinition(prior,configuration))throw Failure(409,"BACKTEST.SETUP.SAVED_REVISION_IMMUTABLE");
  if(prior is null)await RequireNextRevisionAsync(c,t,configuration,token);
  foreach(var p in payloads)await PutPayloadAsync(c,t,p.Payload,p.Bytes,p.Sha,token);
  foreach(var reference in configuration.Sessions)await RequireReferenceAsync(c,t,reference,configuration.Definition.PayloadContractVersion,token);
  if(current is not null&&Same(current.Configuration,configuration)){await t.CommitAsync(token);return current;}
  if(prior is null)await InsertConfigurationAsync(c,t,configuration,token);
  var selected=await WriteSelectionAsync(c,t,current,configuration,token);await t.CommitAsync(token);return selected;
 }
 async Task<BacktestingPreparedStoreSelection> SelectCoreAsync(long expectedSelectionVersion,Guid profileId,long revision,DateOnly session,ImmutableArray<string> strategies,CancellationToken token=default)
 {
  await using var c=await source.OpenConnectionAsync(token);await using var t=await c.BeginTransactionAsync(token);await LockAsync(c,t,token);
  var current=await ReadSelectedAsync(c,t,token);RequireExpected(expectedSelectionVersion,current);
  var saved=await ReadConfigurationAsync(c,t,profileId,revision,token)??throw Failure(404,"BACKTEST.SETUP.CONFIGURATION_NOT_FOUND");
  BacktestingPreparedConfigurationValidation.Selection(saved,session,strategies);
  var selected=saved with{SelectedSessionDate=session,SelectedStrategies=strategies};
  // Selection reads metadata only; prepared payload bytes are not requalified or copied.
  if(current is not null&&Same(current.Configuration,selected)){await t.CommitAsync(token);return current;}
  var result=await WriteSelectionAsync(c,t,current,selected,token);await t.CommitAsync(token);return result;
 }
 internal static void RequireExpected(long expected,BacktestingPreparedStoreSelection? current)
 {if(expected<0||expected!=(current?.SelectionVersion??0))throw Failure(409,"BACKTEST.SETUP.SELECTION_REVISION_CONFLICT");}
 internal static long NextSelectionVersion(BacktestingPreparedStoreSelection? current)=>checked((current?.SelectionVersion??0)+1);
 internal static bool Same(BacktestingPreparedSavedConfiguration a,BacktestingPreparedSavedConfiguration b)
 {using var x=JsonDocument.Parse(JsonSerializer.Serialize(a));using var y=JsonDocument.Parse(JsonSerializer.Serialize(b));return JsonElement.DeepEquals(x.RootElement,y.RootElement);}
 internal static bool SamePreparedDefinition(BacktestingPreparedSavedConfiguration a,BacktestingPreparedSavedConfiguration b)
  =>Same(a with{Definition=a.Definition with{Name=b.Definition.Name},SelectedSessionDate=b.SelectedSessionDate,SelectedStrategies=b.SelectedStrategies},b);
 static void RequireSaved(BacktestingPreparedSavedConfiguration s)
 {
  BacktestingPreparedConfigurationValidation.Definition(s.Definition);
  if(s.Definition.Name.Length>256||s.Sessions.IsDefaultOrEmpty||s.Sessions.Select(x=>x.SessionDate).Distinct().Count()!=s.Sessions.Length
   ||s.Sessions.Any(x=>x.SessionDate<s.Definition.StartDate||x.SessionDate>s.Definition.EndDateInclusive||x.PayloadSha256.Length!=64||x.PayloadSha256.Any(c=>!char.IsAsciiHexDigitLower(c))||x.CoveredStrategies.IsDefaultOrEmpty||x.CoveredStrategies.Distinct().Count()!=x.CoveredStrategies.Length||x.CoveredStrategies.Any(v=>!BacktestingPreparedConfigurationValidation.Strategies.Contains(v))))throw Failure(400,"BACKTEST.SETUP.SESSION_REFERENCES_INVALID");
  BacktestingPreparedConfigurationValidation.Selection(s,s.SelectedSessionDate,s.SelectedStrategies);
  if(JsonSerializer.SerializeToUtf8Bytes(s).Length>MaximumDocumentBytes)throw Failure(400,"BACKTEST.SETUP.CONFIGURATION_LIMIT");
 }
}
