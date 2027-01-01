using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class PreparedFutureDefinitionTests
{
 static readonly DateTimeOffset At=new(2026,11,9,14,30,0,TimeSpan.Zero);
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static InstrumentDefinitionSelection Provider=>new(){SnapshotId=Guid.Parse("532493d5-1747-4347-bf54-06a9b75417d4"),Dataset="GLBX.MDP3",PublisherId=1,InstrumentId=10252,RawSymbol="ESZ6",Root="ES",InstrumentClass="F",Currency="USD",Exchange="XCME",Multiplier=50,TickSize=.25m,ExpirationUtc=new(2026,12,18,14,30,0,TimeSpan.Zero),DefinitionTimestampUtc=new(2026,11,1,12,36,25,TimeSpan.Zero),DefinitionDigest="8987fb80d288db98fa3bfa6d055f374e0c03ec1cac71f8ed612b97174ff8daad",RawDefinitionReference="instrument_definition:532493d517474347bf5406a9b75417d4:GLBX.MDP3:0:0"};
 static FuturesContractV3ReadModel Retained=>StoredFuturesContractDiscovery.Project(Provider,[]) with{LastTradingUtc=null,MappingVersion=null,EvidenceId=null,CalendarVersion=null};
 static EsDailySnapshotAuxiliaryTarget Published=>new(){Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){ConstructionSettings=EsDailyField<EsDailyPolicyScalars>.Present(new()),ContentSha256=EsDailyField<string>.Present(new string('a',64))})};
 [Fact]public void LegacyReferenceFailsFinalGuard(){var failed=EsDailySnapshotFutureDefinitionProjection.Apply(Published,Retained.ContractId,Retained,1794234600000000000);Assert.Throws<InvalidDataException>(()=>BacktestingPreparedFutureDefinition.RequireFinal(failed,Retained.ContractId));}
 [Fact]public void SameProviderRestoresNormalDefinition(){var mapped=BacktestingPreparedFutureDefinition.Project(Retained,Provider,At);Assert.Equal(Provider.DefinitionDigest,mapped.DefinitionDigest);Assert.Equal(Provider.ExpirationUtc,mapped.LastTradingUtc);Assert.Equal("StoredFuturesRollover/v1",mapped.MappingVersion);Assert.Null(Retained.LastTradingUtc);}
 [Fact]public void QualifiedRetainedDefinitionNeedsNoProviderRepair(){Assert.False(BacktestingPreparedFutureDefinition.IsQualified(Retained,Retained.ContractId));Assert.True(BacktestingPreparedFutureDefinition.IsQualified(StoredFuturesContractDiscovery.Project(Provider,[]),Retained.ContractId));}
 [Fact]public void SyntheticReferenceHookIsPreservedAndNeverUsedForGenuineHistory(){
  var complete=EsDailySnapshotFutureDefinitionProjection.Apply(Published,Retained.ContractId,StoredFuturesContractDiscovery.Project(Provider,[]),1794234600000000000);
  var incomplete=EsDailySnapshotFutureDefinitionProjection.Apply(Published,Retained.ContractId,Retained,1794234600000000000);
  var template=new BacktestingPreparedStrategyTemplate("MorningBull",new(),new(),complete.Configuration!,new(),new(),new("Controlled",new string('c',64),"Test.v1",true,"ExplicitReference"));
  BacktestingPreparedFutureDefinition.RequireFinal(BacktestingPreparedReferenceConfiguration.Apply(BacktestingPreparedSourceClassification.SyntheticControlled,template,Retained.ContractId,incomplete),Retained.ContractId);
  Assert.Throws<InvalidDataException>(()=>BacktestingPreparedFutureDefinition.RequireFinal(BacktestingPreparedReferenceConfiguration.Apply(BacktestingPreparedSourceClassification.IndependentHistoricalDerivation,template,Retained.ContractId,incomplete),Retained.ContractId));
 }
 [Theory][InlineData("digest")][InlineData("instrument")][InlineData("publisher")][InlineData("economics")][InlineData("future")]
 public void IncompatibleProviderCannotRepairReference(string kind){var p=Provider;if(kind=="digest")p=p with{DefinitionDigest=new string('b',64)};if(kind=="instrument")p=p with{InstrumentId=42};if(kind=="publisher")p=p with{PublisherId=2};if(kind=="economics")p=p with{TickSize=.5m};if(kind=="future")p=p with{DefinitionTimestampUtc=At.AddTicks(1)};Assert.Throws<InvalidDataException>(()=>BacktestingPreparedFutureDefinition.Project(Retained,p,At));}
 [Fact]public void AllOverlaysKeepExactExpiryAndSelectedExit(){
  var mapped=BacktestingPreparedFutureDefinition.Project(Retained,Provider,At);var actual=EsDailySnapshotFutureDefinitionProjection.Apply(Published,mapped.ContractId,mapped,1794234600000000000);
  actual=actual with{Extensions=actual.Extensions.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailySnapshotProtectionPublication.Create(EsDailyStrategyCode.MorningBull,"policy","profile",new string('b',64),new string('a',64),null,Limits))};
  var selected=EsDailyProtectionConstructionRecipeCodec.Read(EsDailySnapshotProtectionPublication.CreateSelected(EsDailyStrategyCode.MorningBull,"policy","profile",new string('b',64),new string('a',64),null,EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050,29.48m,"ResearchRT","PerOneEs",Limits),Limits);
  var template=new BacktestingPreparedStrategyTemplate("MorningBull",new(),new(),Published.Configuration!,new(),new(),new("Controlled",new string('c',64),"Test.v1",false,"None"),PolicyDeclarations:new(selected,null,null,null,null));
  actual=BacktestingPreparedReferenceConfiguration.Apply(BacktestingPreparedSourceClassification.IndependentHistoricalDerivation,template,mapped.ContractId,actual);actual=BacktestingPreparedSelectedExitConfiguration.Apply(template,actual,false,Limits);
  BacktestingPreparedFutureDefinition.RequireFinal(actual,mapped.ContractId);BacktestingPreparedFutureDefinition.RequireSelectedExit(template,actual,Limits);
  Assert.Equal("1797604200000000000",actual.Configuration!.Value!.ConstructionSettings.Value!.Items.Single(x=>x.Name=="ContractLastTradingNs").Value.Value!.ExactText);
  Assert.Throws<InvalidDataException>(()=>BacktestingPreparedFutureDefinition.RequireSelectedExit(template,actual with{Extensions=Published.Extensions},Limits));
 }
}
