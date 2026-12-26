using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialRuntimeAdapter;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class ActionTapeTests
{
 [Theory][InlineData(false)][InlineData(true)]
 public void Materialized_reader_preserves_the_authored_action_and_rejects_changed_time(bool changeTime)
 {
  var directory=Path.Combine(Path.GetTempPath(),"ifm-materialized-plan-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
  var options=EsDailySnapshotJson.CreateOptions();
  WorkerPinnedFile Write(string name,object value){var bytes=JsonSerializer.SerializeToUtf8Bytes(value,options);var path=Path.Combine(directory,name);File.WriteAllBytes(path,bytes);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));}
  T Convert<T>(object value)=>JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value,options),options)!;
  try
  {
   var original=Inputs();var subject=Subject();var limits=new EsDailyCanonicalLimits(128,2097152,10000);
   var actual=original.Select(s=>s with{Identity=s.Identity with{GroupId=s.Identity.GroupId+"/actual",EvaluationId=s.Identity.EvaluationId+"/actual",SnapshotId=s.Identity.SnapshotId+"/actual"}}).Select(s=>s with{SnapshotHash=EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(s),limits)}).ToImmutableArray();
   var template=Write("template.json",new{snapshots=original,expectedOutcome="MUST_NOT_ESCAPE"});var raw=Write("raw.json",new{Controlled=true});
   var authored=Tape(subject,original) with{SnapshotCase=template,OriginalRawSource=raw};var tape=Write("authored.json",authored);
   var actions=Write("actions.json",authored with{Actions=[authored.Actions[0] with{GroupId=actual[0].Identity.GroupId,SourceAvailableNs=Available+(changeTime?1:0)}]});
   var snapshots=Write("snapshots.json",new FinancialMaterializedSnapshotInputs(1,"FinancialMaterializedSnapshotInputs.v1",subject,template,tape,actual));
   var mapping=original.Zip(actual).Select(p=>new FinancialMaterializedEvaluation(p.First.Identity.EvaluationId,p.Second.Identity.EvaluationId,p.First.Identity.StrategyCode)).ToImmutableArray();
   var diff=Write("diff.json",new FinancialMaterializedWhitelistDiff(1,"FinancialMaterializedWhitelistDiff.v1",subject,template,snapshots,original.Zip(actual).Select(p=>new FinancialMaterializedEvaluationDiff(p.First.Identity.EvaluationId,p.Second.Identity.EvaluationId,FinancialMaterializedWhitelistRules.Require(p.First,p.Second).ToImmutableArray())).ToImmutableArray()));
   var metadata=Write("component-metadata.json",new{Controlled=true});
   var descriptor=Write("descriptor.json",new FinancialMaterializedCaseDescriptor(1,"FinancialMaterializedCaseDescriptor.v1",subject,template,tape,snapshots,actions,metadata,metadata,diff,mapping));
   var envelope=Convert<FinancialOwnedInvocationEnvelope>(new{Subject=subject,ClockAndCausalTape=tape,Worker=new{Case=template,MutableDirectory=directory}});
   var native=Convert<FinancialProtectionNativeRecipe>(new{Subject=subject,ClockAndCausalTape=tape,OriginalRawSource=raw,MaximumRawFrames=1710});
   var prepared=Convert<FinancialPreparedOwners>(new{Subject=subject,MaterializedCaseInputs=descriptor});
   var binding=Convert<SnapshotRuntimeProfileBinding>(new{Manifest=new{TransportLimits=new{MaximumDepth=128,MaximumSnapshotBytes=2097152,MaximumCollectionCount=10000,MaximumCaseBytes=33554432}}});
   if(changeTime){Assert.Throws<InvalidDataException>(()=>FinancialSnapshotActionPlan.ReadMaterialized(envelope,native,prepared,binding));return;}
   var plan=FinancialSnapshotActionPlan.ReadMaterialized(envelope,native,prepared,binding);var action=Assert.Single(plan.AtActuallyAppliedSource(1407,Available));
   Assert.Equal(authored.Actions[0].ActionId,action.Source.ActionId);Assert.Equal(actual[0].Identity.GroupId,action.Source.GroupId);Assert.Equal(4,action.Snapshots.Length);Assert.All(action.Snapshots,s=>Assert.EndsWith("/actual",s.Identity.EvaluationId));Assert.Empty(plan.AtActuallyAppliedSource(1406,Available-1));
  }
  finally{Directory.Delete(directory,true);}
 }
}
