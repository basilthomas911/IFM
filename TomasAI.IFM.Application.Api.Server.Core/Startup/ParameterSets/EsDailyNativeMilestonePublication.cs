using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailyNativeMilestone(string Kind,long DcOrdinal,EsDailySourceTuple Source);
public sealed record EsDailyNativeMilestoneObservation(string SourceKind,string TechnicalIdentity,Guid TriggerId,Guid SourceEpoch,long OriginalRow,long EventNs,ImmutableArray<EsDailyNativeMilestone> Milestones,bool CoveredByActualIti,bool OriginalPrefixComplete);
/// <summary>Projects existing native first-event tuples only. No thresholds, strategy windows, eligibility or account state.</summary>
public static class EsDailyNativeMilestonePublication
{
 public static EsDailyStrategySnapshot Attach(EsDailyStrategySnapshot snapshot,EsDailyNativeMilestoneObservation observation)=>snapshot with{SnapshotHash=null,Extensions=snapshot.Extensions.SetItem(Version,EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(new{observation.SourceKind,observation.TechnicalIdentity,observation.TriggerId,observation.SourceEpoch,observation.OriginalRow,observation.EventNs,observation.CoveredByActualIti,observation.OriginalPrefixComplete,Milestones=observation.Milestones.Select(m=>new{m.Kind,m.DcOrdinal,m.Source.Ordinal,m.Source.EventNs,Price=m.Source.Price.ToString(CultureInfo.InvariantCulture),PriceNumericType="Decimal"})})))};
 public const string Version="ES.Daily.NativePriceMilestone.v1";
 public static EsDailyNativeMilestoneObservation? Extract(EsDailyRetainedSourceFacts facts,bool originalPrefixComplete,bool actualItiAtRow)
 {
  var f=facts.Frame;var row=f.OriginalSourceOrdinal;
  if(facts.SourceEpoch==Guid.Empty||row is null or <=0||f.EventNs<=0)return null;
  var found=ImmutableArray.CreateBuilder<EsDailyNativeMilestone>();
  void Add(EsDailyWaveCheckpoint? wave,string kind,Func<EsDailyWaveCheckpoint,EsDailySourceTuple?> read){if(wave?.SourceFactsCompleteSinceDc!=true||wave.DcSourceTuple is not{Ordinal:>0} dc||dc.Ordinal>=row)return;var tuple=read(wave);if(tuple is not null&&tuple.Ordinal==row&&tuple.EventNs==f.EventNs&&tuple.Price==f.Price&&!found.Any(x=>x.Kind==kind&&x.DcOrdinal==dc.Ordinal))found.Add(new(kind,dc.Ordinal,tuple));}
  foreach(var w in new[]{facts.BullWave,facts.ReplacedBullWave}){Add(w,"Bull.First15Crossing",x=>x.First15Crossing);Add(w,"Bull.First25Crossing",x=>x.First25Crossing);Add(w,"Bull.FirstExtension",x=>x.FirstExtension);}
  foreach(var w in new[]{facts.BearWave,facts.ReplacedBearWave}){Add(w,"Bear.FirstHalfCrossing",x=>x.FirstHalfCrossing);Add(w,"Bear.FirstExtension",x=>x.FirstExtension);}
  if(found.Count==0)return null;
  var identity=string.Create(CultureInfo.InvariantCulture,$"{Version}/{facts.SourceEpoch:D}/{row}/{f.EventNs}");
  return new(Version,identity,new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0,16)),facts.SourceEpoch,row.Value,f.EventNs,found.ToImmutable(),actualItiAtRow,originalPrefixComplete);
 }
}
