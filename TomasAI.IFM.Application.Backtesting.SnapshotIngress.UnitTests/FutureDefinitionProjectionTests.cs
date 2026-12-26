using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;

public sealed class FutureDefinitionProjectionTests
{
 [Theory][InlineData(true)][InlineData(false)]
 public void ExactDefinitionFlowsToComposerWithoutDateOrExpirationSubstitution(bool hasLastTrading)
 {
  var s=Input();var expiry=DateTimeOffset.UnixEpoch.AddTicks((At+500_000_000)/100);
  var definition=new FuturesContractV3ReadModel{ContractId=s.InstrumentSession.Value!.Contract.Value!,Symbol="ES",Dataset="GLBX.MDP3",SchemaVersion=1,
   MultiplierValue=50,TickSize=.25m,DefinitionDigest=new string('a',64),LastTradingUtc=hasLastTrading?expiry:null,
   ExpirationUtc=expiry.AddDays(1),LastTradeDate=DateOnly.FromDateTime(expiry.UtcDateTime)};
  var target=EsDailySnapshotFutureDefinitionProjection.Apply(new(){Configuration=s.Configuration},definition.ContractId,definition,At);
  var field=target.Configuration!.Value!.ConstructionSettings.Value!.Items.Single(x=>x.Name=="ContractLastTradingNs").Value;
  s=s with{Configuration=target.Configuration,Extensions=s.Extensions.SetItems(target.Extensions),SnapshotHash=null};s=s with{SnapshotHash=EsDailySnapshotWire.Hash(s,Limits)};
  var assessment=new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s));
  if(hasLastTrading){Assert.Equal(EsDailyBusinessDecision.Composed,assessment.Decision);Assert.Equal(At+500_000_000,EsDailyComposedCandidateCodec.Read(assessment.Checks.Single(x=>x.RuleCode==EsDailyComposedCandidateCodec.CheckCode).Actual).ValidUntilNs);Assert.Equal(At.ToString(),field.SourceReceipt!.AvailableNs.Value!.ExactText);Assert.Equal("1",field.SourceReceipt.SourceVersion.Value);Assert.Equal(64,field.SourceReceipt.PayloadSha256.Value!.Length);}
  else {Assert.Equal(EsDailyFieldStatus.NotCaptured,field.Status);Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,assessment.Decision);}
 }
 [Fact]public void NonUtcOrUnqualifiedDefinitionCannotCreatePreciseExpiry(){var s=Input();var d=new FuturesContractV3ReadModel{ContractId=s.InstrumentSession.Value!.Contract.Value!,SchemaVersion=1,Symbol="ES",Dataset="GLBX.MDP3",MultiplierValue=50,TickSize=.25m,DefinitionDigest=new string('a',64),LastTradingUtc=DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(1))};var target=EsDailySnapshotFutureDefinitionProjection.Apply(new(){Configuration=s.Configuration},d.ContractId,d,At);Assert.Equal(EsDailyFieldStatus.NotCaptured,target.Configuration!.Value!.ConstructionSettings.Value!.Items.Single(x=>x.Name=="ContractLastTradingNs").Value.Status);}
}

