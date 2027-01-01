using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyFactOnlyPressureSource(EsDailyPriceVolumeState? State,long UnfinishedSecondNs,double UnfinishedSecondClose,double UnfinishedSecondVolume);
public sealed record EsDailyNativeNumericPresence(bool Ema20,bool Ema50,bool Ema200,bool Atr14);
public sealed record EsDailyFactOnlyNativePublication(EsDailyRetainedSourceFacts Facts,string Contract,DateOnly Session,string OriginalInputSha256,
 Guid? BullDcObservationId,Guid? BearDcObservationId,string ProfileVersion,string ProfileSha256,bool OriginalPrefixComplete,EsDailyFactOnlyPressureSource? Pressure=null,
 long? BullDcAtrSequence=null,long? BearDcAtrSequence=null,DateOnly? BullDcAtrValueDate=null,DateOnly? BearDcAtrValueDate=null,EsDailyPressureWindowFacts? PressureFacts=null,
 EsDailyNativeNumericPresence? CurrentNumericPresence=null,EsDailyNativeNumericPresence? BullDcNumericPresence=null,EsDailyNativeNumericPresence? BearDcNumericPresence=null,EsDailyNativeMilestoneObservation? MilestoneObservation=null,GenerateFuturesItiSignalCommand? OriginalSource=null);
/// <summary>Separate bounded factual namespace; legacy financial owners cannot overwrite these source views.</summary>
public sealed class EsDailyFactOnlyNativeMemory(int capacity=4096)
{
 readonly object gate=new();readonly Dictionary<(Guid,long),EsDailyFactOnlyNativePublication> entries=[];
 readonly HashSet<(Guid,long)> conflicts=[];readonly Queue<(Guid,long)> order=[];
 public int Count{get{lock(gate)return entries.Count;}}
 public bool IsConflict(Guid epoch,long ordinal){lock(gate)return conflicts.Contains((epoch,ordinal));}
 public bool TryRead(Guid epoch,long ordinal,out EsDailyFactOnlyNativePublication? publication){lock(gate){if(conflicts.Contains((epoch,ordinal))){publication=null;return false;}return entries.TryGetValue((epoch,ordinal),out publication);}}
 public void Conflict(Guid epoch,long ordinal){lock(gate){if(entries.ContainsKey((epoch,ordinal)))conflicts.Add((epoch,ordinal));}}
 public void Publish(EsDailyFactOnlyNativePublication publication)
 {
  if(capacity<1)throw new ArgumentOutOfRangeException(nameof(capacity));var facts=publication.Facts;var key=(facts.SourceEpoch,facts.Frame.OriginalSourceOrdinal??facts.Frame.Ordinal);
  lock(gate){if(entries.TryGetValue(key,out var old)){if(!SameOriginal(old,publication)||old.ProfileSha256!=publication.ProfileSha256)conflicts.Add(key);return;}
   entries.Add(key,publication);order.Enqueue(key);while(entries.Count>capacity){var expired=order.Dequeue();entries.Remove(expired);conflicts.Remove(expired);}}
 }
 static bool SameOriginal(EsDailyFactOnlyNativePublication first,EsDailyFactOnlyNativePublication next)=>first.OriginalSource is {} original?next.OriginalSource is {} other&&EsDailyOriginalSourceIdentity.Same(original,other):next.OriginalSource is null&&first.OriginalInputSha256==next.OriginalInputSha256;
 public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger,EsDailyCanonicalLimits limits,EsDailyEmaProvenanceMemory? provenance,EsDailySnapshotMarketMemory? indicators=null)
 =>ReadCore(trigger,limits,provenance,indicators,false);
 /// <summary>Live typed fact projection; no canonical snapshot capture, serialization, content hash or diagnostic extension materialization.</summary>
 public EsDailySnapshotSourceView? ReadRuntime(EsDailySnapshotCaptureTrigger trigger,EsDailyEmaProvenanceMemory? provenance=null,EsDailySnapshotMarketMemory? indicators=null)
 =>ReadCore(trigger,null,provenance,indicators,true);
 EsDailySnapshotSourceView? ReadCore(EsDailySnapshotCaptureTrigger trigger,EsDailyCanonicalLimits? limits,EsDailyEmaProvenanceMemory? provenance,EsDailySnapshotMarketMemory? indicators,bool runtime)
 {
  if(!Guid.TryParse(trigger.SourceEpoch,out var epoch)||trigger.SourceOrdinal is not {} ordinal||!TryRead(epoch,ordinal,out var publication)||publication is null)return null;
  var view=runtime?EsDailyRetainedFactsSnapshotAdapter.TryCreateRuntimeFacts(publication.Facts,trigger):EsDailyRetainedFactsSnapshotAdapter.TryCreate(publication.Facts,trigger,limits!);if(view is null)return null;view=EsDailySnapshotWaveAbsencePublication.Apply(view,publication.Facts,publication.OriginalPrefixComplete,trigger);
  var runtimeMilestone=runtime&&publication.MilestoneObservation is{} typedMilestone?EsDailyNativeMilestonePublication.RuntimeValue(typedMilestone):null;
  var targets=view.Targets.ToImmutableDictionary(p=>p.Key,p=>{
   var s=p.Value;var isBull=p.Key is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
   var originalObservation=isBull?publication.BullDcObservationId:publication.BearDcObservationId;
   s=s with{DcIndicators=Presence(s.DcIndicators,isBull?publication.BullDcNumericPresence:publication.BearDcNumericPresence)};
   if(s.MorningBear.Value is {} morningBear)s=s with{MorningBear=s.MorningBear with{Value=morningBear with{SignalIndicators=Presence(morningBear.SignalIndicators,publication.CurrentNumericPresence)}}};
   if(provenance is not null&&originalObservation is {} observation&&trigger.KnowledgeCutNs is {} cut){
    var exact=provenance.ReadObservation(publication.Contract,publication.Session,observation,cut);
    if(exact.Status==EsDailyFieldStatus.SourceFault)s=s with{DcIndicators=exact};
    if(exact.Value is {} e&&s.DcIndicators.Value is {} native)s=s with{DcIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(native with{Ema20=e.Ema20,Ema50=e.Ema50,Ema200=e.Ema200,Warm=e.Warm,Valid=e.Valid,CohortId=e.CohortId,EmaReceipt=e.EmaReceipt,AvailableNs=e.AvailableNs,CompletionPolicyId=e.CompletionPolicyId})};
   }
   var metadata=runtime?null:new Dictionary<string,EsDailyCanonicalValue>{{"version",new EsDailyCanonicalValue.String(publication.ProfileVersion)},{"profileSha256",new EsDailyCanonicalValue.String(publication.ProfileSha256)},{"originalInputSha256",new EsDailyCanonicalValue.String(publication.OriginalInputSha256)},{"originalPrefixComplete",new EsDailyCanonicalValue.Boolean(publication.OriginalPrefixComplete)},{"eligibilityEvaluated",new EsDailyCanonicalValue.Boolean(false)},{"acceptedDecisionCreated",new EsDailyCanonicalValue.Boolean(false)}};
   var wave=isBull?publication.Facts.BullWave:publication.Facts.BearWave;
   var pressure=EsDailySnapshotPressurePublication.Create(publication,wave?.Direction);
   s=s with{MorningBull=s.MorningBull.Value is {} mb?s.MorningBull with{Value=mb with{Pressure=pressure}}:s.MorningBull,AfternoonBullFade=s.AfternoonBullFade.Value is {} ab?s.AfternoonBullFade with{Value=ab with{Pressure=pressure}}:s.AfternoonBullFade,AfternoonBearExtension=s.AfternoonBearExtension.Value is {} ae?s.AfternoonBearExtension with{Value=ae with{Pressure=pressure}}:s.AfternoonBearExtension};
   var atrSequence=isBull?publication.BullDcAtrSequence:publication.BearDcAtrSequence;var atrDate=isBull?publication.BullDcAtrValueDate:publication.BearDcAtrValueDate;
   if(indicators is not null&&atrSequence is {} sequence&&atrDate is {} date&&trigger.KnowledgeCutNs is {} atrCut){
    var exact=indicators.ReadOriginalAtr(publication.Contract,date,sequence,atrCut);
    if(exact.Status==EsDailyFieldStatus.SourceFault)s=s with{DcIndicators=exact};
    else if(exact.Value is {} e&&s.DcIndicators.Value is {} native){
     if(native.Atr14.Value?.BitsHex!=e.Atr14.Value?.BitsHex)s=s with{DcIndicators=new(){Status=EsDailyFieldStatus.SourceFault,Reason="Original native ATR differs from exact original source cohort."}};
     else s=s with{DcIndicators=s.DcIndicators with{Value=native with{AtrReceipt=e.AtrReceipt,AvailableNs=MaxAvailable(native.AvailableNs,e.AvailableNs)}}};
    }
   }
   if(runtime)return runtimeMilestone is null?s:s with{Extensions=s.Extensions.SetItem(EsDailyNativeMilestonePublication.Version,runtimeMilestone)};
   s=s with{Extensions=s.Extensions.SetItem("ES.Daily.FactOnlyNativeSource.v1",new EsDailyCanonicalValue.Map(metadata!.ToImmutableArray()))};return publication.MilestoneObservation is{} milestoneObservation?EsDailyNativeMilestonePublication.Attach(s,milestoneObservation):s;
  });var available=targets.Values.Select(s=>long.TryParse(s.DcIndicators.Value?.AvailableNs.Value?.ExactText,System.Globalization.CultureInfo.InvariantCulture,out var ns)?ns:0).Append(view.AvailableNs).Max();return view with{Targets=targets,AvailableNs=available};
 }
 static EsDailyField<EsDailyIndicatorFacts> Presence(EsDailyField<EsDailyIndicatorFacts> field,EsDailyNativeNumericPresence? presence)=>field.Value is {} f?field with{Value=f with{Ema20=presence?.Ema20==true?f.Ema20:new(),Ema50=presence?.Ema50==true?f.Ema50:new(),Ema200=presence?.Ema200==true?f.Ema200:new(),Atr14=presence?.Atr14==true?f.Atr14:new()}}:field;
 static EsDailyField<EsDailyNumber> MaxAvailable(EsDailyField<EsDailyNumber> a,EsDailyField<EsDailyNumber> b)=>long.TryParse(a.Value?.ExactText,out var x)&&long.TryParse(b.Value?.ExactText,out var y)?(x>=y?a:b):new();
}

