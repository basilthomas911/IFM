using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed record BacktestingPreparedTrustedImport(string Id,string PayloadPath,long Bytes,string Sha256,BacktestingPreparedRangeDefinition? DefaultDefinition=null,IReadOnlyList<DateOnly>? CoveredDates=null);
/// <summary>Explicit input import only. Paths and pins are installed by trusted host configuration, never HTTP.</summary>
public sealed class BacktestingPreparedTrustedFileCatalog(IEnumerable<BacktestingPreparedTrustedImport> installed):IBacktestingPreparedInputPreparer,IBacktestingPreparedEditorInputCatalog
{
 readonly ImmutableDictionary<string,BacktestingPreparedTrustedImport> imports=installed.ToImmutableDictionary(x=>x.Id,StringComparer.Ordinal);
 public IReadOnlyList<BacktestingPreparedEditorTrustedInput> Describe()=>imports.Values.OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new BacktestingPreparedEditorTrustedInput(x.Id,x.DefaultDefinition?.SourceId,x.CoveredDates?.ToImmutableArray()??[],x.CoveredDates is not null,x.DefaultDefinition)).ToArray();
 public async Task<ImmutableArray<BacktestingPreparedSessionPayload>> PrepareAsync(BacktestingPreparedPreparationRequest request,CancellationToken token)
 {
  if(!imports.TryGetValue(request.TrustedInputId,out var entry))throw new BacktestingControlFailure(404,"BACKTEST.PREPARED.TRUSTED_INPUT_NOT_FOUND");
  if(entry.Bytes is <1 or >BacktestingPreparedLimits.MaximumSupportedPreparedBytes||entry.Bytes>request.Definition.Limits.MaximumPreparedBytes)throw new BacktestingControlFailure(400,"BACKTEST.PREPARED.IMPORT_BYTE_LIMIT");
  await using var stream=new FileStream(entry.PayloadPath,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
  if(stream.Length!=entry.Bytes)throw new BacktestingControlFailure(400,"BACKTEST.PREPARED.IMPORT_PIN_MISMATCH");
  var bytes=new byte[checked((int)entry.Bytes)];await stream.ReadExactlyAsync(bytes,token).ConfigureAwait(false);
  if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=entry.Sha256)throw new BacktestingControlFailure(400,"BACKTEST.PREPARED.IMPORT_PIN_MISMATCH");
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes)??throw new BacktestingControlFailure(400,"BACKTEST.PREPARED.IMPORT_UNREADABLE");
  if(!request.Sessions.Contains(payload.SessionDate))throw new BacktestingControlFailure(409,"BACKTEST.PREPARED.TRUSTED_INPUT_NO_COVERAGE");
  payload=BacktestingPreparedEditorBindings.Apply(payload,request.Definition);BacktestingPreparedConfigurationValidation.Payload(payload,request.Definition);return [payload];
 }
}
