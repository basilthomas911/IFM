using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;

/// <summary>Controlled prior decisions, actual composition/risk and owner financial math; no actor host or broker.</summary>
public sealed class SnapshotSingleActorCompatibilityTests
{
 internal static (EsDailyStrategySnapshot Snapshot,ImmutableArray<EsDailyOperatorResult> Results) Inputs(EsDailyStrategyCode code,bool fullSizeEvidence=false)
 {
  var s=ControlledProtectionFixture.Source(SnapshotRiskFixture.Ready(code));
  if(fullSizeEvidence){
   // Independent cold evidence-size fixture: the individual snapshot remains below its
   // canonical limit, while the complete snapshot plus actual results exceeds 1 MiB.
   var originalBytes=JsonSerializer.SerializeToUtf8Bytes(s,EsDailySnapshotJson.CreateOptions()).Length;
   s=s with{Extensions=s.Extensions.Add("Controlled.FullSizeFinancialEvidence.v1",new EsDailyCanonicalValue.String(new string('x',1_020_000-originalBytes))),SnapshotHash=null};
   s=s with{SnapshotHash=EsDailySnapshotWire.Hash(s,EsDailySnapshotRiskInputCodec.Limits)};
  }
  var results=ImmutableArray.CreateBuilder<EsDailyOperatorResult>();
  EsDailyOperatorResult Prior(EsDailyOperator op)=>new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId="ControlledPrior/"+op,Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.Eligible,EvaluatorVersion="ControlledPrior.v1",ReasonCode="Controlled",Explanation="Controlled upstream financial-boundary fixture"};
  void Add(EsDailyOperatorResult result)=>results.Add(result with{PreviousResults=results.Select(r=>new EsDailyResultReference(r.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits),r.Operator)).ToImmutableArray()});
  Add(Prior(EsDailyOperator.RegimeDiscovery));Add(Prior(EsDailyOperator.MarketCondition));Add(Selected(s));
  var output=new EsDailySnapshotCompositionPolicy().Assess(s,results[2]);Assert.True(output.Decision==EsDailyBusinessDecision.Composed,output.Explanation);
  Add(Prior(EsDailyOperator.OrderComposition) with{BusinessDecision=output.Decision,Checks=output.Checks});
  output=new EsDailySnapshotRiskPolicy(Limits).Assess(s,results[3]);Assert.True(output.Decision==EsDailyBusinessDecision.RiskApproved,output.Explanation);
  Add(Prior(EsDailyOperator.RiskManagement) with{BusinessDecision=output.Decision,Checks=output.Checks});
  return(s,results.ToImmutable());
 }
 [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public async Task ActualOpeningCommandUsesLosslessEnvelopeAndOwnerFinancialMath(EsDailyStrategyCode code)
  =>await VerifyOpening(code,false);
 [Fact]public async Task FullSizeSnapshotAndActualDecisionsUseBoundedTypedFinancialHandoff()
  =>await VerifyOpening(EsDailyStrategyCode.MorningBull,true);
 static async Task VerifyOpening(EsDailyStrategyCode code,bool fullSizeEvidence)
 {
  var(s,results)=Inputs(code,fullSizeEvidence);var at=DateTime.UnixEpoch.AddTicks(At/100);var authority=SnapshotRiskFixture.Authority(s).Authority;var generation=Guid.NewGuid();var grantId=Guid.NewGuid();var manifest=new string('e',64);
  var deployments=Enumerable.Range(0,4).Select(i=>authority.DeploymentKey with{Id=i==(int)code?authority.DeploymentKey.Id:Guid.NewGuid()}).ToArray();
  var refs=deployments.Select(key=>new FinancialAuthorityReference{AuthorityEpoch=1,DeploymentKey=key,ValidUntilUtc=at.AddSeconds(1)}).ToArray();
  var published=Enum.GetValues<EsDailyExecutionPolicy>().Select((strategy,i)=>new EsDailyPublishedPortfolioRiskPolicy(strategy,100,SnapshotRiskFixture.Policy().Serialize(),SnapshotRiskFixture.Policy().Hash(),authority with{DeploymentKey=deployments[i]},refs[i])).ToArray();
  var grant=new EsDailyExecutionGrant{GrantId=grantId,OwnerGeneration=generation,PortfolioId=100,FundId=200,AccountAlias="Paper.Synthetic",Lane="Emulator/Paper.Synthetic/ES/Daily",CommittedEventId=42,Envelope=EsDailySnapshotRiskProposalCodec.Read(results[4]).Sizing.Requirements!,ExactContract=s.InstrumentSession.Value!.Contract.Value!,PolicyHash=manifest,AvailableCash=1_000_000,AuthorityEpoch=1,DeploymentAuthorities=refs,ValidUntilUtc=at.AddSeconds(1)};
  var permit=new EsDailyExecutionHostPermit();var producer=new EsDailyExecutionCommandProducer(permit,new FixedClock(at));producer.Publish(grant,new(){CoverageComplete=true,BrokerOwnerEpoch=1,SnapshotRevision=1,ObservedAtUtc=at},permit);
  Assert.False(producer.TryPrepare(s,results,out _,out var unprotectedReason));Assert.Equal("SnapshotProtectionOwnerNotReady",unprotectedReason);
  var controlledInput=new EsDailySnapshotRiskInputEnvelope(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),s.Identity.EvaluationId,s,results);controlledInput=controlledInput with{Protection=ControlledProtectionFixture.Proof(controlledInput,grantId,generation)};
  Assert.True(producer.TryPrepareEnvelope(controlledInput,out var command,out var reason),reason);Assert.Equal(0,command!.OrderId);Assert.Equal(0,command.TradeId);Assert.Null(command.Proposal!.CalculatedRiskEvidence);
  var envelope=EsDailySnapshotRiskInputCodec.Decode(command.Proposal.RiskCalculationInput);Assert.Equal(s.Identity.EvaluationId,envelope.EvaluationId);Assert.Equal(s.Identity.EvaluationId,envelope.Snapshot.Identity.EvaluationId);Assert.Equal(command.Proposal.DecisionId,envelope.TechnicalDecisionId);Assert.False(Guid.TryParse(envelope.EvaluationId,out _));
  Assert.True(EsDailySubmissionInputSnapshot.TryFreeze(command.Proposal,out var detached));Assert.Equal(command.Proposal.RiskCalculationInput,detached!.RiskCalculationInput);
  if(fullSizeEvidence){Assert.True(command.Proposal.RiskCalculationInput.Length>EsDailySubmissionInputLimits.LegacyMaximumBytes);Assert.True(command.Proposal.RiskCalculationInput.Length<=EsDailySnapshotRiskInputCodec.MaximumEnvelopeBytes);Assert.Equal(1_048_576,EsDailySnapshotRiskInputCodec.Limits.MaxBytes);}
  var evaluator=new EsDailyPortfolioRiskEvaluator(grantId,generation,manifest,published);var actual=evaluator.Calculate(grant,command.Proposal,at);Assert.True(actual.Approved,actual.Reason);Assert.Equal(EsDailySnapshotRiskProposalCodec.Read(results[4]).Unit.LossCharge,actual.Requirements!.LossCharge);
  var restrictive=new EsDailyPortfolioRiskEvaluator(grantId,generation,manifest,published.Select(p=>p with{SizingAuthority=p.SizingAuthority with{PerTradeLossBudget=1}}).ToArray());Assert.False(restrictive.Calculate(grant,command.Proposal,at).Approved);
  var corrupt=command.Proposal with{LimitPrice=command.Proposal.LimitPrice+.25m};corrupt=corrupt with{PayloadHash=EsDailyExecutionPayloadHash.Compute(corrupt)};Assert.False(evaluator.Calculate(grant,corrupt,at).Approved);
  var originalCandidate=EsDailyComposedCandidateCodec.Read(results[3]);var tightenedComposition=results[3] with{Checks=results[3].Checks.Select(c=>c.RuleCode==EsDailyComposedCandidateCodec.CheckCode?c with{Actual=EsDailyComposedCandidateCodec.Write(originalCandidate with{TrailDistance=.25m})}:c).ToImmutableArray()};
  var tightenedHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(tightenedComposition,EsDailySnapshotJson.CreateOptions())),Limits);
  var tightenedResults=results.SetItem(3,tightenedComposition).SetItem(4,results[4] with{PreviousResults=results[4].PreviousResults.SetItem(3,results[4].PreviousResults[3] with{ContentSha256=tightenedHash})});
  corrupt=command.Proposal with{RiskCalculationInput=EsDailySnapshotRiskInputCodec.Encode(envelope with{ActualResults=tightenedResults})};corrupt=corrupt with{PayloadHash=EsDailyExecutionPayloadHash.Compute(corrupt)};
  Assert.Equal("SnapshotFrozenProtectionMismatch",evaluator.Calculate(grant,corrupt,at).Reason);
  var collected=new List<EsDailySnapshotOpeningReceipt>();var boundary=new EsDailySnapshotOpeningHandoff(new EsDailySnapshotOpeningPreparation(),new("SnapshotDecision",true,false),1,2*1024*1024,collected.Add);
  await boundary.DispatchAsync(s,results,CancellationToken.None);var receipt=Assert.Single(collected);Assert.Equal("NotDispatchedByProfile",receipt.Disposition);Assert.Null(receipt.OwnerReceipt);
  var bytes=receipt.PreparedRequest.ToArray();Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),receipt.RequestHash);
  var intent=EsDailySnapshotRiskInputCodec.Decode(bytes);Assert.Equal(s.Identity.EvaluationId,intent.EvaluationId);
  intent=intent with{Protection=ControlledProtectionFixture.Proof(intent,grantId,generation)};bytes=EsDailySnapshotRiskInputCodec.Encode(intent);Assert.True(producer.TryPrepareEnvelope(intent,out var frozen,out reason),reason);Assert.Equal(0,frozen!.OrderId);Assert.Equal(0,frozen.TradeId);Assert.Equal(intent.TechnicalDecisionId,frozen.Proposal!.DecisionId);Assert.Equal(bytes,frozen.Proposal.RiskCalculationInput);Assert.Equal(EsDailyExecutionPayloadHash.Compute(frozen.Proposal),frozen.Proposal.PayloadHash);
 }
 [Fact]public void EnvelopeRejectsMissingPriorTamperedHashAndOmittedStage()
 {
  var(s,r)=Inputs(EsDailyStrategyCode.MorningBull);EsDailySnapshotRiskInputEnvelope Input(ImmutableArray<EsDailyOperatorResult> records)=>new(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),s.Identity.EvaluationId,s,records);
  Assert.Throws<InvalidDataException>(()=>EsDailySnapshotRiskInputCodec.Encode(Input(r.RemoveAt(0))));
  Assert.Throws<InvalidDataException>(()=>EsDailySnapshotRiskInputCodec.Encode(Input(r.SetItem(4,r[4] with{PreviousResults=r[4].PreviousResults.RemoveAt(0)}))));
  Assert.Throws<InvalidDataException>(()=>EsDailySnapshotRiskInputCodec.Encode(Input(r.SetItem(4,r[4] with{PreviousResults=r[4].PreviousResults.SetItem(0,r[4].PreviousResults[0] with{ContentSha256=new string('a',64)})}))));
  Assert.False(EsDailySnapshotRiskInputCodec.IsSnapshot([0x90]));Assert.Throws<InvalidDataException>(()=>EsDailySnapshotRiskInputCodec.Decode([0x90]));
 }
 [Fact]public void OtherwiseValidCompleteEvidenceCannotExceedTheTotalEnvelopeBound()
 {
  var(s,original)=Inputs(EsDailyStrategyCode.MorningBull,true);var records=ImmutableArray.CreateBuilder<EsDailyOperatorResult>();
  for(var i=0;i<original.Length;i++){
   var result=original[i] with{PreviousResults=records.Select(r=>new EsDailyResultReference(r.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits),r.Operator)).ToImmutableArray()};
   if(i<2)result=result with{Explanation=new string('x',600_000)};
   records.Add(result);
  }
  var input=new EsDailySnapshotRiskInputEnvelope(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),s.Identity.EvaluationId,s,records.ToImmutable());
  EsDailySnapshotRiskInputCodec.Validate(input);
  Assert.True(JsonSerializer.SerializeToUtf8Bytes(input,EsDailySnapshotJson.CreateOptions()).Length>EsDailySnapshotRiskInputCodec.MaximumEnvelopeBytes);
  Assert.Equal("Snapshot risk envelope exceeds byte limit.",Assert.Throws<InvalidDataException>(()=>EsDailySnapshotRiskInputCodec.Encode(input)).Message);
 }
 sealed class FixedClock(DateTime at):TimeProvider{public override DateTimeOffset GetUtcNow()=>new(at);}
}
