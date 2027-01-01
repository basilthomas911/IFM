using TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentSavedQueries
{
 sealed partial class SavedReader
 {
  readonly SemaphoreSlim payloadGate=new(1,1);(Guid Profile,long Revision,DateOnly Date,string Hash,BacktestingPreparedSessionPayload Payload)? cachedPayload;
  async Task<BacktestingResidentOutput> SourceOutputAsync(BacktestingResidentSavedResult s,CancellationToken t,bool load=false)
  {
   var output=Output(s);BacktestingPreparedSessionPayload? payload=null;var refs=s.DurableReferences;
   var current=resident.Current;
   if(current is not null&&current.ProfileId==s.PreparedProfileId&&current.Revision==s.ConfigurationRevision&&current.SessionDate==s.Input.StartDate&&current.PayloadSha256==refs.PreparedPayloadSha256)payload=current.Payload;
   else if(s.PreparedProfileId is{} profile){await payloadGate.WaitAsync(t);try{
    if(cachedPayload is{} p&&p.Profile==profile&&p.Revision==s.ConfigurationRevision&&p.Date==s.Input.StartDate&&p.Hash==refs.PreparedPayloadSha256)payload=p.Payload;
    else if(load&&prepared is not null){var config=(await prepared.ListAsync(t)).SingleOrDefault(c=>c.Definition.ProfileId==profile&&c.Definition.Revision==s.ConfigurationRevision);if(config?.Sessions.SingleOrDefault(c=>c.SessionDate==s.Input.StartDate)?.PayloadSha256!=refs.PreparedPayloadSha256)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_PREPARED_REFERENCE_MISMATCH");var loaded=await prepared.LoadSessionAsync(profile,s.ConfigurationRevision,s.Input.StartDate,t);if(loaded.SessionDate!=s.Input.StartDate||loaded.LoadedByteLength<=0||loaded.CausalSource is null)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_PREPARED_SOURCE_MISMATCH");payload=loaded;cachedPayload=(profile,s.ConfigurationRevision,s.Input.StartDate,refs.PreparedPayloadSha256,loaded);}
   }finally{payloadGate.Release();}}
   if(payload?.CausalSource is not{} source)return output;
   if(refs.ConsumedSourceRows<0||refs.ConsumedSourceRows>source.Trades.Length||refs.ConsumedSourceRows>0&&(refs.LastConsumedAvailableNs is{} last?source.Trades[refs.ConsumedSourceRows-1].AvailableNs!=last:refs.ConsumedSourceRows!=source.Trades.Length))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_CONSUMED_CUT_MISMATCH");
   var trades=new SavedSource(payload,refs.ConsumedSourceRows,s.SourceSignals);return output with{RuntimeView=new(s.Run.RunId,s.Run.Generation,s.Run.Revision,s.SourceEpoch,0,[],output.Result?.IsPartial??false){SourceProgress=new(s.Run.RunId,s.SourceEpoch,trades,refs.ConsumedSourceRows){ConsumedSignals=trades.SignalCount}}};
  }
  public async Task<object> ChartsAsync(Guid id,long gen,string? date,string? after,int limit,CancellationToken t)
  {var c=await LoadAsync(id,gen,t);var output=await SourceOutputAsync(c.Saved,t,true);if(output.RuntimeView is null)throw new BacktestingControlFailure(503,"BACKTEST.RESIDENT.SAVED_CHART_SOURCE_UNAVAILABLE");return BacktestingResidentSavedDisplayProjection.Charts(output,date,after,limit);}
  sealed class SavedSource(BacktestingPreparedSessionPayload payload,int consumed,System.Collections.Immutable.ImmutableArray<BacktestingResidentSourceSignal> signals):IBacktestingResidentSourceTrades,IBacktestingResidentBarHistory,IBacktestingResidentPresentationHistory,IBacktestingResidentSourceSignals
  {
   public bool HasSignalCoverage=>!signals.IsDefault;
   public int SignalCount=>signals.IsDefault?0:signals.Length;
   public BacktestingResidentSourceSignal SignalAt(int index)=>signals[index];
   public int RowCount=>payload.CausalSource!.Trades.Length;public int ConsumedRows=>consumed;public BacktestingPreparedEsBarSource? EsBarHistory=>payload.EsBarHistory;
   public BacktestingPreparedPresentationHistory? PresentationHistory=>payload.PresentationHistory;
   public BacktestingResidentSourceTrade? TradeAt(int index){if(index<0||index>=consumed)return null;var x=payload.CausalSource!.Trades[index];return new(x.OriginalSourceOrdinal,x.EventNs,x.AvailableNs,x.Price);}
  }
 }
}
