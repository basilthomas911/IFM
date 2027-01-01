using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed partial class EsDailyRuntimePayloadMaterializer
{
 static ImmutableArray<EsDailyCheck> Checks(ImmutableArray<EsDailyRuntimeCheck> input,EsDailyRuntimeWireContext context)
 {
  var result=context.MaterializeChecks(input).ToBuilder();
  for(var i=0;i<input.Length;i++){
   if(input[i].Actual is EsDailyRuntimeValidity validity)result[i]=EsDailyOperatorValidityCodec.Check(validity.ValidUntilNs,validity.Explanation);
   else if(input[i].RuleCode=="OC.PROTECTION_CONSTRUCTION_RECIPE"&&input[i].Actual is EsDailyProtectionConstructionRecipe recipe)result[i]=result[i] with{Actual=EsDailyProtectionConstructionRecipeCodec.Write(recipe)};
  }
  return result.ToImmutable();
 }
 static ImmutableArray<EsDailyCheck> Replace(ImmutableArray<EsDailyCheck> input,string rule,EsDailyCanonicalValue actual,EsDailyCanonicalValue required)
 {var b=input.ToBuilder();var count=0;for(var i=0;i<b.Count;i++)if(b[i].RuleCode==rule){count++;b[i]=b[i] with{Actual=actual,Required=required};}if(count!=1)throw new InvalidDataException("Exactly one actual payload check required.");return b.ToImmutable();}
 static string Hash<T>(T value,EsDailyCanonicalLimits limits)
 {var node=(EsDailyCanonicalValue.Map)EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,EsDailySnapshotJson.CreateOptions()));return EsDailyCanonical.Hash(node with{Entries=node.Entries.Where(e=>e.Key!="contentHash").ToImmutableArray()},limits);}
 static EsDailyField<string> T(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> N(long value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","PhysicalUtc",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static string Opportunity(EsDailyRuntimeOpportunityKey key,EsDailyCanonicalLimits limits)
 {
  string[] values=["EsDailyOpportunity.v1",key.Namespace,key.Scope,key.Strategy.ToString(),key.Contract,key.ValueDate,key.Epoch,key.Clock,key.Direction,key.DcOrdinal.ToString(CultureInfo.InvariantCulture)];
  return "esdaily.opportunity.v1:"+EsDailyCanonical.Hash(new EsDailyCanonicalValue.List(values.Select(v=>(EsDailyCanonicalValue)new EsDailyCanonicalValue.String(v)).ToImmutableArray()),limits);
 }
 static EsDailySourceReceipt Receipt(EsDailyRuntimeConsumption value,EsDailyRuntimeSelectionGroup group,EsDailyRuntimeWireContext context)
 {
  if(value.ReceiptId==Guid.Empty)throw new InvalidDataException("An unavailable claim has no receipt.");var key=Opportunity(value.Key,context.Limits);var trigger=value.OwnerTrigger??group.Group.Trigger;var owner=EsDailyCanonicalIdentity.GroupId(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId,context.Limits);var disposition=value.Disposition.StartsWith("Already",StringComparison.Ordinal)?value.Disposition[7..]:value.Disposition;
  return new(){SourceId=T("ProcessLocalOpportunityOwner"),SourceVersion=T("EsDailyVolatileClaim.v1"),EventId=T(value.ReceiptId.ToString("D")),StreamId=T(key),AvailableNs=N(value.AvailableNs),PayloadSha256=T(Hash(new{key,group=owner,disposition},context.Limits))};
 }
}
