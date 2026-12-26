using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Backend-installed input-only imports. HTTP accepts an ID, never a file path or manufactured run snapshot.</summary>
public sealed class BacktestingPreparedTrustedInputCatalog : IBacktestingPreparedInputPreparer,IBacktestingPreparedEditorInputCatalog
{
 readonly ImmutableDictionary<string,ImmutableArray<BacktestingPreparedSessionPayload>> entries;
 public BacktestingPreparedTrustedInputCatalog(IReadOnlyDictionary<string,ImmutableArray<BacktestingPreparedSessionPayload>> inputs)=>entries=inputs.ToImmutableDictionary(StringComparer.Ordinal);
 public IReadOnlyList<BacktestingPreparedEditorTrustedInput> Describe()=>entries.Select(e=>new BacktestingPreparedEditorTrustedInput(e.Key,e.Value.FirstOrDefault() is{} p?p.CausalSource?.Provenance.SourceId??p.ReplayRecords.FirstOrDefault()?.Provenance.SourceId:null,e.Value.Select(p=>p.SessionDate).ToImmutableArray(),true)).ToArray();
 public Task<ImmutableArray<BacktestingPreparedSessionPayload>> PrepareAsync(BacktestingPreparedPreparationRequest request,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  if(!entries.TryGetValue(request.TrustedInputId,out var saved))throw new BacktestingControlFailure(404,"BACKTEST.PREPARED.TRUSTED_INPUT_NOT_FOUND");
  var selected=saved.Where(x=>request.Sessions.Contains(x.SessionDate)).ToImmutableArray();
  if(selected.IsDefaultOrEmpty)throw new BacktestingControlFailure(409,"BACKTEST.PREPARED.TRUSTED_INPUT_NO_COVERAGE");
  selected=selected.Select(p=>BacktestingPreparedEditorBindings.Apply(p,request.Definition)).ToImmutableArray();
  foreach(var p in selected)BacktestingPreparedConfigurationValidation.Payload(p,request.Definition);
  return Task.FromResult(selected);
 }
}

