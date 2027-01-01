using System.Text.Json;
using System.Text.RegularExpressions;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Definitions;

/// Tests consume actual successor output, never fabricate indicator or source data.
public sealed class PreparedOutlookCoverageTests
{
 static string Output=>Environment.GetEnvironmentVariable("IFM_OUTLOOK_QUALIFICATION_OUTPUT")??throw new InvalidOperationException("Actual successor output path required");
 static string Request=>Environment.GetEnvironmentVariable("IFM_OUTLOOK_QUALIFICATION_REQUEST")??throw new InvalidOperationException("Exact cold preparation request required");
 static readonly Lazy<(BacktestingPreparedPresentationHistory History,BacktestingPreparedSessionPayload Payload)> Input=new(()=>{
  using var request=JsonDocument.Parse(File.ReadAllBytes(Request));var payloadPath=request.RootElement.EnumerateObject().Single(x=>x.Name.Equals("PayloadPath",StringComparison.OrdinalIgnoreCase)).Value.GetString()!;
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(payloadPath),BacktestingPreparedConfigurationValidation.Json)!;
  var history=JsonSerializer.Deserialize<BacktestingPreparedPresentationHistory>(File.ReadAllBytes(Path.Combine(Output,"presentation-history.json")),BacktestingPreparedConfigurationValidation.Json)!;return(history,payload);
 });
 static DateTimeOffset At(long ns)=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);
 static IEnumerable<MarketAnalyticsSignalMetadata?> Metadata(MarketOutlookReadModel v)=>[v.FuturesRsiSignal is{IsWarm:true}r?r.Metadata:null,v.FuturesAdxSignal is{IsWarm:true}d?d.Metadata:null,v.FuturesAtrSignal is{IsWarm:true}a?a.Metadata:null,v.FuturesMacdSignal is{IsWarm:true}m?m.Metadata:null];
 [Fact]public void Actual_output_demonstrates_all_missing_normal_components_with_genuine_warm_values(){
  var history=Input.Value.History;Assert.NotEmpty(history.Outlook);var values=history.Outlook.Select(x=>x.Value).ToArray();
  Assert.Contains(values,v=>v.FuturesRsiSignal is{IsWarm:true});Assert.Contains(values,v=>v.FuturesTdiSignal is not null);
  Assert.Contains(values,v=>v.FuturesVwapSignal is{IsWarm:true,Vwap:>0});Assert.Contains(values,v=>v.FuturesAdxSignal is{IsWarm:true});
  Assert.Contains(values,v=>v.FuturesAtrSignal is{IsWarm:true,AtrValue:>0,AtrRatio:not null});Assert.Contains(values,v=>v.FuturesMacdSignal is{IsWarm:true});
  Assert.Contains(values,v=>v.LatestItiTrendSignal is not null);Assert.Contains(values,v=>v.FuturesEmaSignal is{IsWarm:true});Assert.Contains(values,v=>v.FuturesBbSignal is{IsWarm:true});
 }
 [Fact]public void Normal_intraday_periods_and_signal_timeframes_are_preserved(){
  foreach(var row in Input.Value.History.Outlook){var v=row.Value;
   if(v.FuturesRsiSignal is{} r){Assert.Equal(TimeFrameType.FiveMinutes,r.TimePeriod);Assert.Equal(13,r.PeriodLength);}
   if(v.FuturesTdiSignal is{} t){Assert.Equal(TimeFrameType.FiveMinutes,t.TimePeriod);Assert.Equal(FuturesTdiConfiguration.StandardConfigurationId,t.ConfigurationId);Assert.Equal(13,t.RsiPeriod);Assert.Equal(2,t.PriceLinePeriod);Assert.Equal(7,t.SignalLinePeriod);Assert.Equal(34,t.MarketBasePeriod);Assert.Equal(34,t.VolatilityBandPeriod);}
   if(v.FuturesAdxSignal is{} d){Assert.Equal(TimeFrameType.FiveMinutes,d.TimePeriod);Assert.Equal(14,d.PeriodLength);}
   if(v.FuturesAtrSignal is{} a){Assert.Equal(TimeFrameType.FiveMinutes,a.TimePeriod);Assert.Equal(14,a.PeriodLength);}
   if(v.FuturesMacdSignal is{} m){Assert.Equal(TimeFrameType.FiveMinutes,m.TimePeriod);Assert.Equal(12,m.FastEmaPeriod);Assert.Equal(26,m.SlowEmaPeriod);Assert.Equal(9,m.SignalEmaPeriod);}
   if(v.FuturesEmaSignal is{} e)Assert.Equal(TimeFrameType.Daily,e.Metadata.TimeFrame);
   if(v.FuturesBbSignal is{} b)Assert.Equal(TimeFrameType.Daily,b.Metadata.TimeFrame);
   if(v.LatestItiTrendSignal is{} i)Assert.Equal(TimeFrameType.Daily,i.TimePeriod);
  }
 }
 [Fact]public void All_published_components_keep_exact_contract_value_date_and_finite_values(){
  var (history,payload)=Input.Value;var contract=payload.CausalSource!.Contract;
  foreach(var row in history.Outlook){var v=row.Value;Assert.Equal(contract,v.ContractId);Assert.Equal(payload.SessionDate,v.ValueDate);
   foreach(var metadata in Metadata(v).Where(x=>x is not null)){Assert.Equal(contract,metadata!.ContractId);Assert.Equal(payload.SessionDate,metadata.ValueDate);Assert.Equal(TimeFrameType.FiveMinutes,metadata.TimeFrame);Assert.True(metadata.IsValid);}
   if(v.FuturesRsiSignal is{} r){Assert.True(double.IsFinite(r.RSI));Assert.InRange(r.RSI,0,100);if(r.IsWarm)Assert.NotNull(r.Metadata);}
   if(v.FuturesAdxSignal is{} d){Assert.True(double.IsFinite(d.AdxValue));Assert.True(double.IsFinite(d.PlusDI));Assert.True(double.IsFinite(d.MinusDI));if(d.IsWarm)Assert.NotNull(d.Metadata);}
   if(v.FuturesAtrSignal is{IsWarm:true} a){Assert.NotNull(a.Metadata);Assert.True(double.IsFinite(a.AtrValue));Assert.NotNull(a.AtrRatio);Assert.True(double.IsFinite(a.AtrRatio!.Value));}
   if(v.FuturesMacdSignal is{} m){Assert.True(double.IsFinite(m.Histogram));Assert.True(double.IsFinite(m.MacdLine));Assert.True(double.IsFinite(m.SignalLine));if(m.IsWarm)Assert.NotNull(m.Metadata);}
   if(v.FuturesTdiSignal is{} t){Assert.True(double.IsFinite(t.PriceLine));Assert.True(double.IsFinite(t.SignalLine));Assert.True(double.IsFinite(t.MarketBaseLine));Assert.True(double.IsFinite(t.PriceSignalDivergence));Assert.InRange(t.Rsi,0,100);}
  }
 }
 [Fact]public void Availability_is_truthful_and_historical_observations_are_never_labeled_live(){
  var values=Input.Value.History.Outlook.Select(x=>x.Value).ToArray();
  foreach(var v in values){Assert.NotEqual(MarketOutlookSnapshotSource.DatabentoLive,v.SnapshotSource);
   if(v.RsiAvailability==MarketOutlookInputAvailability.Available)Assert.True(v.FuturesRsiSignal is{IsWarm:true});
   if(v.TdiAvailability==MarketOutlookInputAvailability.Available)Assert.NotNull(v.FuturesTdiSignal);
   if(v.AdxAvailability==MarketOutlookInputAvailability.Available)Assert.True(v.FuturesAdxSignal is{IsWarm:true});
   if(v.AtrAvailability==MarketOutlookInputAvailability.Available)Assert.True(v.FuturesAtrSignal is{IsWarm:true,AtrValue:>0,AtrRatio:not null});
   if(v.MacdAvailability==MarketOutlookInputAvailability.Available)Assert.True(v.FuturesMacdSignal is{IsWarm:true});
   if(v.VwapAvailability==MarketOutlookInputAvailability.Available)Assert.True(v.FuturesVwapSignal is{IsWarm:true,Vwap:>0});
   if(v.VixFuturesPrice is null)Assert.NotEqual(MarketOutlookInputAvailability.Available,v.VxAvailability);
  }
  Assert.Contains(values,v=>v.RsiAvailability==MarketOutlookInputAvailability.Available);Assert.Contains(values,v=>v.TdiAvailability==MarketOutlookInputAvailability.Available);
  Assert.Contains(values,v=>v.AdxAvailability==MarketOutlookInputAvailability.Available);Assert.Contains(values,v=>v.AtrAvailability==MarketOutlookInputAvailability.Available);
  Assert.Contains(values,v=>v.MacdAvailability==MarketOutlookInputAvailability.Available);Assert.Contains(values,v=>v.VwapAvailability==MarketOutlookInputAvailability.Available);
 }
 [Fact]public void Every_observation_and_component_is_causal_at_its_prepared_cut(){
  var (history,payload)=Input.Value;var last=payload.CausalSource!.Trades[^1].AvailableNs;long previous=long.MinValue;
  foreach(var row in history.Outlook){Assert.True(row.AvailableNs>=previous);previous=row.AvailableNs;Assert.True(row.AvailableNs<=last);var cut=At(row.AvailableNs);var v=row.Value;Assert.True(v.MarketDataAsOfUtc<=cut.UtcDateTime);
   foreach(var m in Metadata(v).Where(x=>x is not null)){Assert.True(m!.MarketDataAsOfUtc<=cut);Assert.True(m.CalculatedAtUtc<=cut);}
   if(v.FuturesVwapSignal is{} w)Assert.True(w.AsOfUtc<=cut);
   if(v.FuturesTdiSignal is{} t)Assert.True(t.SourceEventTimestamp<=cut.UtcDateTime);
  }
 }
 [Fact]public void Shared_projection_keeps_the_actual_model_and_never_selects_future_or_foreign_date(){
  var (history,payload)=Input.Value;var first=history.Outlook[0];Assert.Null(BacktestingResidentDisplayProjection.PresentationAt(history,first.AvailableNs-1,payload.SessionDate).Outlook);
  Assert.Null(BacktestingResidentDisplayProjection.PresentationAt(history,history.Outlook[^1].AvailableNs,payload.SessionDate.AddDays(1)).Outlook);
  foreach(var index in new[]{0,history.Outlook.Length/2,history.Outlook.Length-1}){var row=history.Outlook[index];var actual=BacktestingResidentDisplayProjection.PresentationAt(history,row.AvailableNs,payload.SessionDate);Assert.Same(row.Value,actual.Outlook);}
 }
 [Fact]public void Ordinary_renderer_keeps_exactly_the_existing_thirty_two_control_keys(){
  var source=File.ReadAllText(Path.Combine(Environment.GetEnvironmentVariable("IFM_OUTLOOK_QUALIFICATION_REPOSITORY")??throw new InvalidOperationException("Exact repository source root required"),"TomasAI.IFM.UI.Rust.eGui/src/market/market_outlook.rs"));source=source[source.IndexOf("pub fn draw")..source.IndexOf("fn pair(")];
  var keys=Regex.Matches(source,"\\(\"[^\"]+\", \"([^\"]+)\"\\)").Select(x=>x.Groups[1].Value).ToArray();Assert.Equal(32,keys.Length);Assert.Equal(32,keys.Distinct().Count());
  Assert.All(new[]{"vwap","mdi","adx","atr","macd","rsi","tdiDirection","tdiStrength","tdiMarketState","tdiCross","tdiDivergence","upTrendLimit","downLimitTrigger","trendExtreme","trendReversal","trend"},k=>Assert.Contains(k,keys));
 }
 [Fact]public void Derived_trade_signal_timestamp_uses_normal_second_precision_historical_clock_not_wall_time(){
  foreach(var row in Input.Value.History.Outlook){var signal=row.Value.FuturesTradeSignal;if(signal is null)continue;var at=At(row.AvailableNs).UtcDateTime;Assert.Equal(row.Value.ValueDate,signal.ValueDate);Assert.Equal(new TimeOnly(at.Hour,at.Minute,at.Second),signal.Timestamp);}
 }
 [Fact]public void Display_ATR_and_five_minute_EMA_state_use_the_exact_strategy_published_cohort_at_each_cut(){
  static long Ns(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyField<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyNumber> value)=>long.Parse(value.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture);
  static double Number(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyField<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyNumber> value){var n=value.Value!;return n.ExactText is{} text?double.Parse(text,System.Globalization.CultureInfo.InvariantCulture):BitConverter.Int64BitsToDouble(unchecked((long)Convert.ToUInt64(n.BitsHex,16)));}
  var (history,payload)=Input.Value;var cohorts=payload.CausalSource!.Cohorts.Where(x=>x.Value is not null).Select(x=>x.Value!).ToArray();
  foreach(var row in history.Outlook){var cohort=cohorts.Where(x=>Ns(x.AvailableNs)<=row.AvailableNs).MaxBy(x=>Ns(x.AvailableNs));Assert.NotNull(cohort);var atr=row.Value.FuturesAtrSignal;Assert.NotNull(atr);Assert.Equal(BitConverter.DoubleToInt64Bits(Number(cohort!.Atr14)),BitConverter.DoubleToInt64Bits(atr!.AtrValue));Assert.NotNull(atr.Metadata);Assert.True(atr.Metadata!.CalculatedAtUtc>=At(Ns(cohort.AvailableNs)));Assert.True(atr.Metadata.CalculatedAtUtc<=At(row.AvailableNs));Assert.True(atr.Metadata.MarketDataAsOfUtc<=At(Ns(cohort.BarEndNs)));
   var a=Number(cohort.Ema20);var b=Number(cohort.Ema50);var c=Number(cohort.Ema200);var expected=a>b&&b>c?"StronglyBullish":a<b&&b<c?"StronglyBearish":"RangeBound";Assert.Equal(expected,row.Value.FiveMinuteEmaState);
  }
 }
 [Fact]public void Original_daily_source_identity_and_EMA_Bollinger_values_remain_unchanged_at_matching_cuts(){
  var (history,payload)=Input.Value;var original=payload.PresentationHistory;Assert.NotNull(original);Assert.Equal(original!.Provenance.SourceSha256,history.Provenance.SourceSha256);
  var byCut=original.Outlook.GroupBy(x=>x.AvailableNs).ToDictionary(x=>x.Key,x=>x.Last().Value);
  var matching=history.Outlook.Where(row=>byCut.ContainsKey(row.AvailableNs)).ToArray();Assert.NotEmpty(matching);
  foreach(var row in matching){var before=byCut[row.AvailableNs];Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(before.FuturesEmaSignal,BacktestingPreparedConfigurationValidation.Json),JsonSerializer.SerializeToUtf8Bytes(row.Value.FuturesEmaSignal,BacktestingPreparedConfigurationValidation.Json));Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(before.FuturesBbSignal,BacktestingPreparedConfigurationValidation.Json),JsonSerializer.SerializeToUtf8Bytes(row.Value.FuturesBbSignal,BacktestingPreparedConfigurationValidation.Json));}
 }
}
