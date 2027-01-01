using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
/// <summary>Projection of existing first-event tuples; no new threshold or eligibility calculation.</summary>
internal static class RuntimeNativeMilestones
{
 internal static EsDailyNativeMilestoneObservation? Extract(EsDailyRetainedSourceFacts facts,bool complete,bool actualIti)
 {
  var frame=facts.Frame;var row=frame.OriginalSourceOrdinal;
  if(facts.SourceEpoch==Guid.Empty||row is null or<=0||frame.EventNs<=0)return null;
  var found=ImmutableArray.CreateBuilder<EsDailyNativeMilestone>();
  void Add(EsDailyWaveCheckpoint? wave,string kind,EsDailySourceTuple? tuple)
  {
   if(wave?.SourceFactsCompleteSinceDc!=true||wave.DcSourceTuple is not{Ordinal:>0} dc||dc.Ordinal>=row)return;
   if(tuple is not null&&tuple.Ordinal==row&&tuple.EventNs==frame.EventNs&&tuple.Price==frame.Price)
   {foreach(var old in found)if(old.Kind==kind&&old.DcOrdinal==dc.Ordinal)return;found.Add(new(kind,dc.Ordinal,tuple));}
  }
  void Bull(EsDailyWaveCheckpoint? w){Add(w,"Bull.First15Crossing",w?.First15Crossing);Add(w,"Bull.First25Crossing",w?.First25Crossing);Add(w,"Bull.FirstExtension",w?.FirstExtension);}
  void Bear(EsDailyWaveCheckpoint? w){Add(w,"Bear.FirstHalfCrossing",w?.FirstHalfCrossing);Add(w,"Bear.FirstExtension",w?.FirstExtension);}
  Bull(facts.BullWave);Bull(facts.ReplacedBullWave);Bear(facts.BearWave);Bear(facts.ReplacedBearWave);
  if(found.Count==0)return null;
  var identity=string.Create(CultureInfo.InvariantCulture,$"{EsDailyNativeMilestonePublication.Version}/{facts.SourceEpoch:D}/{row}/{frame.EventNs}");
  // An opaque local event ID, not a content hash. TechnicalIdentity retains the complete source tuple.
  return new(EsDailyNativeMilestonePublication.Version,identity,Guid.NewGuid(),facts.SourceEpoch,row.Value,frame.EventNs,found.ToImmutable(),actualIti,complete);
 }
}
/// <summary>Optional immutable source audit; invoked only by explicit wire materialization.</summary>
internal sealed record RuntimeNativeMilestoneAudit(EsDailyNativeMilestoneObservation Observation):IEsDailyRuntimeSourceAudit
{
 public string ExtensionKey=>EsDailyNativeMilestonePublication.Version;
 public EsDailyCanonicalValue MaterializeValue()
 {
  var facts=new EsDailyStrategySnapshot{Identity=EsDailyRuntimeCaptureOwner.FactsIdentity(new("RuntimeMilestone","Audit",Observation.TriggerId),EsDailyStrategyCode.MorningBull)};
  return EsDailyNativeMilestonePublication.Attach(facts,Observation).Extensions[ExtensionKey];
 }
}
