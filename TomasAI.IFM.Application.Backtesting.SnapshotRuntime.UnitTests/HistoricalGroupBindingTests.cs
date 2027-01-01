using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
public sealed class HistoricalGroupBindingTests
{
 static readonly EsDailyCanonicalLimits Limits=ProfileBindingTests.Limits;static readonly string Hash=new('a',64);
 sealed class Inputs:IDisposable{
  public readonly ProfileBindingTests.Fixture Profile=new(EsDailyProfile.SnapshotWorkflowResearchComparison);
  public readonly EsDailySnapshotCase Case;public readonly EsDailyScenarioOrder Item;public readonly byte[] Bytes;public readonly EsDailyHistoricalProducerManifest Producer;
  public Inputs(){var snapshots=EsDailySnapshotCapture.Capture(new("ControlledResearch","IndependentNoExpectedInput",Guid.NewGuid()),null,Limits);var id=snapshots[0].Identity.GroupId;var groupHash=EsDailyHistoricalScenarioCodec.GroupHash(snapshots,Limits);
   Producer=new(1,EsDailyHistoricalScenarioCodec.ProducerContract,"ControlledProducer",Hash,"Ticks",new("SourceInventory","inventory",Hash),[],[new("Market.Quote",EsDailyHistoricalFieldOriginKind.Absent,[],null,null,"Original quote was not retained.")],ImmutableDictionary<string,string>.Empty.Add(id,groupHash));Bytes=JsonSerializer.SerializeToUtf8Bytes(Producer,EsDailySnapshotJson.CreateOptions());var physical=Convert.ToHexStringLower(SHA256.HashData(Bytes));
   var number=new EsDailyNumber(EsDailyNumericType.Int64,"ns","ExplicitComponentClock",ExactText:"100");Item=new("original-source-1",number,number with{Unit="ordinal",ExactText="1"},0,EsDailyHistoricalScenarioCodec.ScenarioKind,EsDailyHistoricalScenarioCodec.Write(new(id,Producer.ProducerId,physical,groupHash)));
   var origin=number with{Unit="nanoseconds",ExactText="0"};var speed=origin with{Unit="ratio",ExactText="1"};
   Case=new(){CaseId="ControlledResearchCase",ContentHash=Hash,Profile=EsDailyProfile.SnapshotWorkflowResearchComparison,Provenance=new(){Classification=EsDailyField<string>.Present("ExplicitMissingHistoricalFacts")},FreshState=new("ControlledResearch","explicit-owned-recipe","NonExecuting","NoFinancialAuthority",[],[]),Clock=new("ExplicitComponentClock","1","Source","Scenario","UTC",origin,origin,speed,speed),EffectPolicy=Profile.Policy,Snapshots=snapshots,CausalSourceManifests=[new(EsDailyHistoricalScenarioCodec.ProducerReferenceKind,Producer.ProducerId,physical,"held-producer.json")],Scenario=[Item],Completion=new(origin,origin,origin,[],[])};
  }
  public SnapshotHistoricalResolvedGroup Resolve(EsDailySnapshotCase? value=null,EsDailyScenarioOrder? item=null,byte[]? bytes=null)=>SnapshotHistoricalGroupBinding.Resolve(value??Case,Profile.Bind(),item??Item,_=>bytes??Bytes,Limits);
  public void Dispose()=>Profile.Dispose();
 }
 [Fact]public void ActualPinnedResearchProfileBindsExactSourceDescriptorAndFourSnapshotsWithoutReadingAssertions(){using var f=new Inputs();var actual=f.Resolve(f.Case with{Assertions=[new("poison-unread-expected","UnknownToProducer","NotConsumed",new EsDailyCanonicalValue.String("Expected outputs must not become inputs"),[])]});Assert.Equal(4,actual.Snapshots.Length);Assert.False(actual.ObservedMarketAndFinancialParityQualified);Assert.Equal(f.Producer,actual.Producer with{Fields=f.Producer.Fields,SnapshotGroups=f.Producer.SnapshotGroups,Inputs=f.Producer.Inputs});}
 [Fact]public void UnknownExpectedPayloadFieldsAreRefusedBeforeArtifactRead(){using var f=new Inputs();var map=(EsDailyCanonicalValue.Map)f.Item.Input;var changed=f.Item with{Input=map with{Entries=map.Entries.Add(KeyValuePair.Create<string,EsDailyCanonicalValue>("expectedTrades",new EsDailyCanonicalValue.List([])))}};var reads=0;Assert.Throws<InvalidDataException>(()=>SnapshotHistoricalGroupBinding.Resolve(f.Case,f.Profile.Bind(),changed,_=>{reads++;return f.Bytes;},Limits));Assert.Equal(0,reads);}
 [Fact]public void ChangedSourceDescriptorOrSealedSnapshotCannotReuseOriginalPin(){using var f=new Inputs();Assert.Throws<InvalidDataException>(()=>f.Resolve(bytes:[1,2,3]));var first=f.Case.Snapshots[0] with{Provenance=EsDailyField<EsDailyProvenance>.Present(new(){Classification=EsDailyField<string>.Present("Changed")})};Assert.Throws<InvalidDataException>(()=>f.Resolve(f.Case with{Snapshots=f.Case.Snapshots.SetItem(0,first)}));}
 [Fact]public void DescriptorCannotPromoteModeledMissingInputsToObservedMarketFinancialParity(){using var f=new Inputs();Assert.Throws<InvalidDataException>(()=>EsDailyHistoricalScenarioCodec.ValidateManifest(f.Producer with{ClaimsObservedMarketAndFinancialParity=true}));Assert.Throws<InvalidDataException>(()=>EsDailyHistoricalScenarioCodec.ValidateManifest(f.Producer with{Fields=[new("Market.Quote",EsDailyHistoricalFieldOriginKind.ObservedSource,[],null,null,null)]}));Assert.Throws<InvalidDataException>(()=>f.Resolve(f.Case with{Profile=EsDailyProfile.ApplicationLifecycle}));}
}
