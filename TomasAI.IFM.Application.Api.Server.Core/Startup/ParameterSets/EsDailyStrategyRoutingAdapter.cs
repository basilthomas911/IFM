using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Reads only resident routing facts: no data retrieval, history traversal or serialization.</summary>
public static class EsDailyStrategyRoutingAdapter
{
 static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
 public static EsDailyStrategyRouterInput BuildInput(EsDailySnapshotCaptureTrigger trigger,EsDailyTypedSnapshotInputs inputs,Guid nonFinancialGeneration,EsDailyRuntimePreparedContext? prepared=null)
 {
  var source=inputs.Source;
  var exact=source is not null&&source.SourceEpoch==trigger.SourceEpoch&&source.SourceOrdinal==trigger.SourceOrdinal&&trigger.KnowledgeCutNs is {} cut&&source.AvailableNs<=cut;
  var first=source?.Targets.Values.FirstOrDefault();var sessionField=EsDailyInstrumentSessionMerge.Apply(first?.InstrumentSession??new(),trigger.InstrumentFacts);
  foreach(var pub in inputs.Publications)if(pub.Namespace==trigger.Namespace&&pub.EvaluationScopeId==trigger.EvaluationScopeId&&pub.Contract==sessionField.Value?.Contract.Value&&pub.SessionDate==sessionField.Value?.ValueDate.Value&&pub.AvailableNs<=trigger.KnowledgeCutNs&&pub.EffectiveFromNs<=trigger.EventNs)
   foreach(var target in pub.Targets.Values)if(target.InstrumentSession is {} published){sessionField=EsDailyInstrumentSessionMerge.Apply(sessionField,published);break;}
  var session=sessionField.Value;
  DateOnly.TryParse(session?.ValueDate.Value,System.Globalization.CultureInfo.InvariantCulture,out var date);
  var envelope=trigger.InstrumentFacts?.Value;var retained=first?.InstrumentSession.Value;
  var conflict=envelope?.Contract is{Status:EsDailyFieldStatus.Present,Value:{} ec}&&retained?.Contract is{Status:EsDailyFieldStatus.Present,Value:{} rc}&&ec!=rc?$"Event contract '{ec}' conflicts with retained source contract '{rc}'.":envelope?.ValueDate is{Status:EsDailyFieldStatus.Present,Value:{} ed}&&retained?.ValueDate is{Status:EsDailyFieldStatus.Present,Value:{} rd}&&ed!=rd?$"Event value date '{ed}' conflicts with retained source value date '{rd}'.":null;
  EsDailyRouterFinancialBinding? binding=null;EsDailyRouterFinancialPublication? financial=null;
  if(inputs.WaveFinancialInput is {} f)
  {
   binding=new(trigger.EvaluationScopeId,f.Broker??"",f.Account??"",f.OwnerGeneration);
   var observedBinding=new EsDailyRouterFinancialBinding(f.RuntimeId??"",f.Broker??"",f.Account??"",f.OwnerGeneration);
   var state=f.AdmissionState!=EsDailyStrategyAdmissionState.Normal?EsDailyRouterFinancialState.RecoveryPending:f.PositionState switch{EsDailyWavePositionState.Flat=>EsDailyRouterFinancialState.Flat,EsDailyWavePositionState.OpeningPending=>EsDailyRouterFinancialState.EntryPending,EsDailyWavePositionState.Open=>EsDailyRouterFinancialState.Open,EsDailyWavePositionState.ClosingAdjustmentPending=>EsDailyRouterFinancialState.ExitPending,_=>EsDailyRouterFinancialState.Unavailable};
   financial=new(){Binding=observedBinding,Revision=f.FinancialPublicationRevision>0?f.FinancialPublicationRevision:f.AdmissionRevision,TradingValueDate=f.TradingValueDate,State=state==EsDailyRouterFinancialState.RecoveryPending?state:f.SignedQuantity.HasValue&&f.FinancialAuthorityUnavailableReason is null?state:EsDailyRouterFinancialState.Unavailable,PositionContract=f.Contract,SignedQuantity=f.SignedQuantity??0,PositionOwner=f.OwnedStrategy,PositionClockId=f.OwnerClockId,PositionWaveId=f.OwnerWaveId,PositionPolicyVersion=f.OwnerPolicyVersion,EsOpenPositionCount=f.EsOpenPositionCount,EsPendingOperationCount=f.EsPendingOperationCount,PendingOperationId=f.ClosingOperationId??f.AdjustmentOperationId??(f.PositionState==EsDailyWavePositionState.OpeningPending?f.OpeningOperationId:null),Reason=f.FinancialAuthorityUnavailableReason??f.Reason,AuthorityRefreshPending=f.AuthorityRefreshPending};
  }
  else if(inputs.FinancialExecutionDisabled)
  {
   binding=new(trigger.EvaluationScopeId,"FinancialExecutionDisabled","NonFinancial",nonFinancialGeneration);
   financial=new(){Binding=binding,Revision=1,TradingValueDate=date,State=EsDailyRouterFinancialState.Flat};
  }

  var result=new EsDailyStrategyRouterInput{SourceEventId=trigger.OriginalTriggerId,GeneratedAt=FromNs(trigger.SignalCreatedNs??trigger.GeneratedNs),TradingValueDate=date,SessionKnown=session is not null&&session.IsTradingSession.Status==EsDailyFieldStatus.Present,IsTradingSession=session?.IsTradingSession.Value?.Value??false,SessionOpen=FromNs(Int(session?.RthStartNs)),EffectiveFlatten=FromNs(Int(session?.FlattenNs)),Contract=session?.Contract.Value,SourceScopeConflict=conflict,FinancialBinding=binding,Financial=financial,Enabled=inputs.EnabledStrategies};
  if(!result.SessionKnown || !result.IsTradingSession || result.GeneratedAt<result.SessionOpen || result.GeneratedAt>=result.EffectiveFlatten || financial is null)return result;
  // Pending/recovery branches consult no native wave, EMA, calibration or competitor configuration.
  if(financial.AuthorityRefreshPending || financial.State is not (EsDailyRouterFinancialState.Flat or EsDailyRouterFinancialState.Open) || financial.EsPendingOperationCount>0)return result;
  if(financial.State==EsDailyRouterFinancialState.Open)
  {
   if(financial.PositionContract!=result.Contract)return result;
   return financial.PositionOwner is {} owner?owner is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade?result with{Bull=Wave(source,owner,exact)}:result with{Bear=Wave(source,owner,exact)}:result;
  }
  var time=TimeZoneInfo.ConvertTime(result.GeneratedAt,Eastern).TimeOfDay;
  var horizon=EsDailyStrategyEntryWindows.At(time);
  if(horizon==EsDailyEnabledStrategies.None)return result;
  var enabled=inputs.EnabledStrategies;var unknownEnabled=EsDailyEnabledStrategies.None;
  foreach(var strategy in Enum.GetValues<EsDailyStrategyCode>())
  {
   if((horizon&(EsDailyEnabledStrategies)(1<<(int)strategy))==0)continue;
   var configuration=prepared?.For(strategy).Facts.Configuration.Value;
   if(exact&&source?.Targets.TryGetValue(strategy,out var target)==true&&target.Configuration.Status==EsDailyFieldStatus.Present)configuration=target.Configuration.Value;
   foreach(var pub in inputs.Publications)if(pub.Namespace==trigger.Namespace&&pub.EvaluationScopeId==trigger.EvaluationScopeId&&pub.Contract==result.Contract&&pub.SessionDate==session?.ValueDate.Value&&pub.AvailableNs<=trigger.KnowledgeCutNs&&pub.EffectiveFromNs<=trigger.EventNs&&pub.Targets.TryGetValue(strategy,out var patch)&&patch.Configuration?.Status==EsDailyFieldStatus.Present)configuration=patch.Configuration.Value;
   var bit=(EsDailyEnabledStrategies)(1<<(int)strategy);
   if((enabled&bit)==0)continue;
   if(configuration?.Enabled is {Status:EsDailyFieldStatus.Present,Value:{} flag}){if(!flag.Value)enabled&=~bit;}
   else unknownEnabled|=bit;
  }
  var bullTarget=(horizon&EsDailyEnabledStrategies.AfternoonBullFade)!=0?EsDailyStrategyCode.AfternoonBullFade:EsDailyStrategyCode.MorningBull;
  var bearTarget=(horizon&EsDailyEnabledStrategies.AfternoonBearExtension)!=0?EsDailyStrategyCode.AfternoonBearExtension:EsDailyStrategyCode.MorningBear;
  return result with{Enabled=enabled,UnknownEnabledStrategies=unknownEnabled,Bull=(horizon&enabled&(EsDailyEnabledStrategies.MorningBull|EsDailyEnabledStrategies.AfternoonBullFade))!=0?Wave(source,bullTarget,exact):new(){State=EsDailyRouterFactState.KnownAbsent},Bear=(horizon&enabled&(EsDailyEnabledStrategies.MorningBear|EsDailyEnabledStrategies.AfternoonBearExtension))!=0?Wave(source,bearTarget,exact):new(){State=EsDailyRouterFactState.KnownAbsent}};
 }
 static EsDailyRouterWave Wave(EsDailySnapshotSourceView? source,EsDailyStrategyCode family,bool exact)
 {
  if(!exact||source is null)return new();
  if(!source.Targets.TryGetValue(family,out var facts))return new();
  var field=facts.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>facts.MorningBull.Value?.Wave,EsDailyStrategyCode.MorningBear=>facts.MorningBear.Value?.Wave,EsDailyStrategyCode.AfternoonBullFade=>facts.AfternoonBullFade.Value?.Wave,_=>facts.AfternoonBearExtension.Value?.Wave};
  if(field?.Status==EsDailyFieldStatus.NotObserved&&field.Value is null&&field.KnownThroughWatermark is {} w&&w.SourceEpoch.Value==source.SourceEpoch&&Int(w.SourceOrdinal)==source.SourceOrdinal&&Int(w.KnownThroughOrdinal)==source.SourceOrdinal&&w.SourceId.Value=="ES.Daily.CertifiedNativeWaveAbsence.v1")return new(){State=EsDailyRouterFactState.KnownAbsent};
  if(field is not{Status:EsDailyFieldStatus.Present,Value:{} wave})return new(){State=field?.Status==EsDailyFieldStatus.SourceFault?EsDailyRouterFactState.Faulted:EsDailyRouterFactState.Missing};
  var dc=facts.DcIndicators.Value;var usable=facts.DcIndicators.Status==EsDailyFieldStatus.Present&&dc?.Warm.Value?.Value==true&&dc.Valid.Value?.Value==true;
  var waveId=wave.WaveId.Value;if(string.IsNullOrWhiteSpace(waveId)&&wave.ClockId.Value is {} clock&&Int(wave.Dc.Value?.SourceOrdinal) is {} ordinal)waveId=source.SourceEpoch+"|"+clock+"|"+ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
  return new(){State=EsDailyRouterFactState.Available,EventMatchesLineage=true,ClockId=wave.ClockId.Value,WaveId=waveId,Direction=wave.Direction.Value switch{"Up"=>1,"Down"=>-1,_=>null},DcInRegularSession=wave.DcInRth.Value?.Value,DcEma20Binary64=usable?Float(dc!.Ema20):null,DcEma50Binary64=usable?Float(dc!.Ema50):null,DcEma200Binary64=usable?Float(dc!.Ema200):null};
 }
 static long? Int(EsDailyField<EsDailyNumber>? field){if(field is not{Status:EsDailyFieldStatus.Present,Value:{} value})return null;var n=EsDailyRuntimeNumber.Parse(value);return n.Parsed&&n.Type==EsDailyNumericType.Int64?n.Int64:null;}
 static double? Float(EsDailyField<EsDailyNumber> field){if(field is not{Status:EsDailyFieldStatus.Present,Value:{} value})return null;var n=EsDailyRuntimeNumber.Parse(value);return n.Parsed?n.Type is EsDailyNumericType.Float64 or EsDailyNumericType.Float32?n.Float64:(double)n.Decimal:null;}
 static DateTimeOffset FromNs(long? value){try{return value is {} ns?DateTimeOffset.UnixEpoch.AddTicks(ns/100):default;}catch(ArgumentOutOfRangeException){return default;}}
}


