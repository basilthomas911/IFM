using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
public sealed record EsDailyBinaryAuditSnapshot(EsDailyStrategySnapshot Facts,Guid? MorningBullGuard,Guid? MorningBullHistory,Guid? AfternoonBullHistory,Guid? AfternoonBearHistory,Guid? Configuration);
public sealed partial class EsDailyBinaryAuditWriter
{
 sealed record SharedFact(Guid Id,short Kind){public bool Committed{get;set;}}
 sealed record SharedRow(SharedFact Fact,(int Offset,int Length) Payload){public Guid Id=>Fact.Id;public short Kind=>Fact.Kind;}
 readonly ConditionalWeakTable<object,SharedFact> sharedFacts=new();
 EsDailyBinaryAuditSnapshot Split(EsDailyStrategySnapshot s,Guid runtime,List<SharedRow> shared,EsDailyBinaryAuditBuffer buffer)
 {
  Guid? Store<T>(EsDailyField<T>? field,short kind,byte tag) where T:class
  {
   if(field is null||field.Status!=EsDailyFieldStatus.Present||field.Value is null)return null;
   if(!sharedFacts.TryGetValue(field,out var value)){Span<byte> bytes=stackalloc byte[16];runtime.TryWriteBytes(bytes);bytes[14]^=tag;value=new(new Guid(bytes),kind);sharedFacts.Add(field,value);}
   if(!value.Committed&&!shared.Any(x=>x.Id==value.Id))shared.Add(new(value,EsDailyBinaryAuditCodec.EncodeInto(buffer,field)));
   return value.Id;
  }
  var bull=s.MorningBull.Value;var afternoonBull=s.AfternoonBullFade.Value;var afternoonBear=s.AfternoonBearExtension.Value;
  var guard=Store(bull?.Guard,1,1);var history=Store(bull?.History,2,2);var afBull=Store(afternoonBull?.History,2,3);var afBear=Store(afternoonBear?.History,2,4);var configuration=Store(s.Configuration,3,5);
  var facts=s with{Configuration=configuration is null?s.Configuration:new(),MorningBull=bull is null?s.MorningBull:s.MorningBull with{Value=bull with{Guard=guard is null?bull.Guard:new(),History=history is null?bull.History:new()}},AfternoonBullFade=afternoonBull is null?s.AfternoonBullFade:s.AfternoonBullFade with{Value=afternoonBull with{History=afBull is null?afternoonBull.History:new()}},AfternoonBearExtension=afternoonBear is null?s.AfternoonBearExtension:s.AfternoonBearExtension with{Value=afternoonBear with{History=afBear is null?afternoonBear.History:new()}}};
  return new(facts,guard,history,afBull,afBear,configuration);
 }
}
