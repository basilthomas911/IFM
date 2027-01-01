using System.Collections.Immutable;
using System.Buffers.Binary;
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
 /// <summary>Typed immutable source evidence shared by all fact views; encoding belongs to the audit boundary.</summary>
 public static EsDailyCanonicalValue RuntimeValue(EsDailyNativeMilestoneObservation o)
 {
  EsDailyCanonicalValue S(string value)=>new EsDailyCanonicalValue.String(value);
  EsDailyCanonicalValue N(long value)=>new EsDailyCanonicalValue.Integer(value.ToString(CultureInfo.InvariantCulture));
  EsDailyCanonicalValue M(params (string Key,EsDailyCanonicalValue Value)[] fields)=>new EsDailyCanonicalValue.Map(fields.Select(p=>KeyValuePair.Create(p.Key,p.Value)).ToImmutableArray());
  return M(("SourceKind",S(o.SourceKind)),("TechnicalIdentity",S(o.TechnicalIdentity)),("TriggerId",S(o.TriggerId.ToString("D"))),("SourceEpoch",S(o.SourceEpoch.ToString("D"))),("OriginalRow",N(o.OriginalRow)),("EventNs",N(o.EventNs)),("CoveredByActualIti",new EsDailyCanonicalValue.Boolean(o.CoveredByActualIti)),("OriginalPrefixComplete",new EsDailyCanonicalValue.Boolean(o.OriginalPrefixComplete)),
   ("Milestones",new EsDailyCanonicalValue.List(o.Milestones.Select(m=>M(("Kind",S(m.Kind)),("DcOrdinal",N(m.DcOrdinal)),("Ordinal",N(m.Source.Ordinal)),("EventNs",N(m.Source.EventNs)),("Price",S(m.Source.Price.ToString(CultureInfo.InvariantCulture))),("PriceNumericType",S("Decimal")))).ToImmutableArray())));
 }

 public static EsDailyNativeMilestoneObservation? Extract(EsDailyRetainedSourceFacts facts,bool originalPrefixComplete,bool actualItiAtRow)=>ExtractCore(facts,originalPrefixComplete,actualItiAtRow,false);
 /// <summary>Producer epoch/ordinal identity for transient typed intent; no cryptographic or content hash on a source tick.</summary>
 public static EsDailyNativeMilestoneObservation? ExtractRuntime(EsDailyRetainedSourceFacts facts,bool originalPrefixComplete,bool actualItiAtRow)=>ExtractCore(facts,originalPrefixComplete,actualItiAtRow,true);
 static EsDailyNativeMilestoneObservation? ExtractCore(EsDailyRetainedSourceFacts facts,bool originalPrefixComplete,bool actualItiAtRow,bool runtime)
 {
  var f=facts.Frame;var row=f.OriginalSourceOrdinal;
  if(facts.SourceEpoch==Guid.Empty||row is null or <=0||f.EventNs<=0)return null;
  var found=ImmutableArray.CreateBuilder<EsDailyNativeMilestone>();
  void Add(EsDailyWaveCheckpoint? wave,string kind,Func<EsDailyWaveCheckpoint,EsDailySourceTuple?> read){if(wave?.SourceFactsCompleteSinceDc!=true||wave.DcSourceTuple is not{Ordinal:>0} dc||dc.Ordinal>=row)return;var tuple=read(wave);if(tuple is not null&&tuple.Ordinal==row&&tuple.EventNs==f.EventNs&&tuple.Price==f.Price&&!found.Any(x=>x.Kind==kind&&x.DcOrdinal==dc.Ordinal))found.Add(new(kind,dc.Ordinal,tuple));}
  foreach(var w in new[]{facts.BullWave,facts.ReplacedBullWave}){Add(w,"Bull.First15Crossing",x=>x.First15Crossing);Add(w,"Bull.First25Crossing",x=>x.First25Crossing);Add(w,"Bull.FirstExtension",x=>x.FirstExtension);}
  foreach(var w in new[]{facts.BearWave,facts.ReplacedBearWave}){Add(w,"Bear.FirstHalfCrossing",x=>x.FirstHalfCrossing);Add(w,"Bear.FirstExtension",x=>x.FirstExtension);}
  if(found.Count==0)return null;
  var identity=string.Create(CultureInfo.InvariantCulture,$"{Version}{(runtime?".ProducerCoordinates.v2":"")}/{facts.SourceEpoch:D}/{row}/{f.EventNs}");
  return new(Version,identity,runtime?ProducerIdentity(facts.SourceEpoch,row.Value):new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0,16)),facts.SourceEpoch,row.Value,f.EventNs,found.ToImmutable(),actualItiAtRow,originalPrefixComplete);
 }
 static Guid ProducerIdentity(Guid epoch,long ordinal)
 {
  Span<byte> bytes=stackalloc byte[16];epoch.TryWriteBytes(bytes);
  BinaryPrimitives.WriteInt64LittleEndian(bytes,BinaryPrimitives.ReadInt64LittleEndian(bytes)^ordinal);
  BinaryPrimitives.WriteInt64LittleEndian(bytes[8..],BinaryPrimitives.ReadInt64LittleEndian(bytes[8..])^0x504D4954492E7632L);
  return new Guid(bytes);
 }
}
