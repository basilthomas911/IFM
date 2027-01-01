using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingFinancialCorrelationTests
{
 sealed class Fixture
 {
  internal readonly Guid Run=Guid.NewGuid(),Workflow=Guid.NewGuid(),Technical=Guid.NewGuid(),CloseDecision=Guid.NewGuid();
  internal readonly EsDailyExecutionGrant Grant=new(){GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid()};
  internal EsDailySingleActorEvidence Evidence;internal EsDailyExecutionProposal Opening,Closing;
  internal BacktestingResidentFinancialReceipt OpenReceipt,CloseReceipt;
  internal Fixture()
  {
   var raw=Input();var scope=Run.ToString("D");var id=raw.Identity;
   raw=raw with{Identity=id with{EvaluationScopeId=scope,
    EvaluationId=EsDailyCanonicalIdentity.EvaluationId(id.Namespace,scope,id.OriginalTriggerId,id.StrategyCode.ToString(),Limits),
    SnapshotId=EsDailyCanonicalIdentity.SnapshotId(id.Namespace,scope,id.OriginalTriggerId,id.StrategyCode.ToString(),Limits),
    GroupId=EsDailyCanonicalIdentity.GroupId(id.Namespace,scope,id.OriginalTriggerId,Limits)}};
   var s=ControlledProtectionFixture.Source(SnapshotRiskFixture.ForSnapshot(raw));var results=ImmutableArray.CreateBuilder<EsDailyOperatorResult>();
   EsDailyOperatorResult Prior(EsDailyOperator op)=>new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId=op==EsDailyOperator.RiskManagement?Workflow.ToString("D"):"ControlledPrior/"+op,Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.Eligible,EvaluatorVersion="ControlledPrior.v1",ReasonCode="Controlled",Explanation="Controlled financial projection fixture"};
   void Add(EsDailyOperatorResult r)=>results.Add(r with{PreviousResults=results.Select(p=>new EsDailyResultReference(p.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(p,EsDailySnapshotJson.CreateOptions())),Limits),p.Operator)).ToImmutableArray()});
   Add(Prior(EsDailyOperator.RegimeDiscovery));Add(Prior(EsDailyOperator.MarketCondition));Add(Selected(s));
   var a=new EsDailySnapshotCompositionPolicy().Assess(s,results[2]);Assert.Equal(EsDailyBusinessDecision.Composed,a.Decision);Add(Prior(EsDailyOperator.OrderComposition) with{BusinessDecision=a.Decision,Checks=a.Checks});
   a=new EsDailySnapshotRiskPolicy(Limits).Assess(s,results[3]);Assert.Equal(EsDailyBusinessDecision.RiskApproved,a.Decision);Add(Prior(EsDailyOperator.RiskManagement) with{BusinessDecision=a.Decision,Checks=a.Checks});
   var input=new EsDailySnapshotRiskInputEnvelope(EsDailySnapshotRiskInputCodec.Version,Technical,s.Identity.EvaluationId,s,results.ToImmutable());
   Opening=new(){IntentId=Guid.NewGuid(),DecisionId=Technical,RiskCalculationInput=EsDailySnapshotRiskInputCodec.Encode(input),Contract="ES20261218"};Opening=Opening with{PayloadHash=EsDailyExecutionPayloadHash.Compute(Opening)};
   Closing=new(){IntentId=Guid.NewGuid(),DecisionId=CloseDecision,ExistingTradeId=42,ExitEvidence=new("PLAN.ES_DAILY.PRICE_TARGET",At,125)};Closing=Closing with{PayloadHash=EsDailyExecutionPayloadHash.Compute(Closing)};
   var broker=new BrokerSubmissionRecovery("paper",1,1,1,1,new("paper","USD",100,100,true,true,1,DateTime.UnixEpoch,[]),[Order(Opening,false),Order(Closing,true)],[],[],[]);
   Evidence=new(Grant,default,default!,[Source(Opening),Source(Closing)],broker,[],null,false);
   OpenReceipt=new(Technical,42,"AcceptedForDispatch","open",null,Opening.IntentId,"broker/"+Opening.IntentId);
   CloseReceipt=new(CloseDecision,42,"ClosingOrderFilled","close",null,Closing.IntentId,"broker/"+Closing.IntentId);
  }
  internal EsDailyTradeExecutionChangedEvent Source(EsDailyExecutionProposal p)=>new(){OwnerGeneration=Grant.OwnerGeneration,Proposal=p};
  internal BrokerRecoveredSubmission Order(EsDailyExecutionProposal p,bool close)=>new(new("paper",BrokerEnvironment.Emulator,"broker/"+p.IntentId,p.IntentId,Guid.NewGuid(),BrokerOrderShape.FuturesOutright,close,[new(Guid.NewGuid(),"ES20261218",close?-1:1,null,null,null,50)],6000,6000,6000,.25m,DateTime.UnixEpoch,"approval","contract",0,0),new(p.IntentId,1,"lane",p.DecisionId,"consumption",1,1,1,42,Grant.GrantId,1),1,1,true,false);
  internal ImmutableArray<BacktestingResidentFinancialReceipt> Read(params BacktestingResidentFinancialReceipt[] receipts)=>BacktestingPreparedRamNormalGraphCreator.CorrelateFinancialReceipts(receipts.ToImmutableArray(),Evidence,Run);
 }
 [Fact]public void Delayed_receipts_bind_both_actual_technical_ids_to_same_original_workflow()
 {
  var f=new Fixture();Assert.Empty(f.Read());var open=Assert.Single(f.Read(f.OpenReceipt));Assert.Equal(f.Workflow,open.WorkflowDecisionId);Assert.Equal(f.Technical,open.DecisionId);Assert.Null(open.ExitReason);
  var close=Assert.Single(f.Read(f.CloseReceipt));Assert.Equal(f.CloseDecision,close.DecisionId);Assert.Equal(f.Workflow,close.WorkflowDecisionId);Assert.Equal(open.EvaluationId,close.EvaluationId);Assert.Equal("PLAN.ES_DAILY.PRICE_TARGET",close.ExitReason);Assert.Equal("OwnerMonitorDeliveryOrdinal",close.ExitOrdinalCoordinate);
 }
 [Fact]public void Foreign_receipt_identifiers_never_link_or_gain_exit_reason()
 {
  var f=new Fixture();foreach(var bad in new[]{f.CloseReceipt with{DecisionId=Guid.NewGuid()},f.CloseReceipt with{TradeId=43},f.CloseReceipt with{OperationId=Guid.NewGuid()},f.CloseReceipt with{BrokerOrderId="foreign"}}){var result=Assert.Single(f.Read(bad));Assert.Null(result.WorkflowDecisionId);Assert.Null(result.ExitReason);}
  Assert.Null(Assert.Single(BacktestingPreparedRamNormalGraphCreator.CorrelateFinancialReceipts([f.CloseReceipt],f.Evidence,Guid.NewGuid())).WorkflowDecisionId);
 }
 [Fact]public void Identical_receipts_orders_sources_are_deduplicated_but_conflicts_fail_closed()
 {
  var f=new Fixture();f.Evidence=f.Evidence with{Sources=[..f.Evidence.Sources,f.Evidence.Sources[0]],Broker=f.Evidence.Broker with{Orders=[..f.Evidence.Broker.Orders,f.Evidence.Broker.Orders[0]]}};
  Assert.Single(f.Read(f.OpenReceipt,f.OpenReceipt));Assert.Equal(2,BacktestingPreparedRamNormalGraphCreator.RetainedFinancialOrders(f.Evidence.Broker).Length);
  Assert.Throws<InvalidDataException>(()=>f.Read(f.OpenReceipt,f.OpenReceipt with{Price=1}));
  var order=f.Evidence.Broker.Orders[0];var changed=order with{Request=order.Request with{Legs=[order.Request.Legs[0] with{ContractId="foreign"}]}};
  Assert.Throws<InvalidDataException>(()=>BacktestingPreparedRamNormalGraphCreator.RetainedFinancialOrders(f.Evidence.Broker with{Orders=[order,changed]}));
  var mutated=f.Opening with{SourceOrdinal=999};mutated=mutated with{PayloadHash=EsDailyExecutionPayloadHash.Compute(mutated)};f.Evidence=f.Evidence with{Sources=[..f.Evidence.Sources,f.Source(mutated)]};Assert.Throws<InvalidDataException>(()=>f.Read(f.OpenReceipt));
 }
 [Fact]public void Uncommitted_or_foreign_owner_closing_evidence_cannot_be_projected()
 {
  var f=new Fixture();f.Evidence=f.Evidence with{Sources=[f.Evidence.Sources[0],f.Evidence.Sources[1] with{OwnerGeneration=Guid.NewGuid()}]};var result=Assert.Single(f.Read(f.CloseReceipt));Assert.Null(result.WorkflowDecisionId);Assert.Null(result.ExitReason);
 }
 [Fact]public void Altered_exit_annotation_with_original_commitment_is_rejected()
 {
  var f=new Fixture();var changed=f.Closing with{ExitEvidence=f.Closing.ExitEvidence! with{Reason="PLAN.ES_DAILY.TRAILING_STOP"}};
  f.Evidence=f.Evidence with{Sources=[f.Source(f.Opening),f.Source(changed)]};
  Assert.Contains("COMMITMENT_CONFLICT",Assert.Throws<InvalidDataException>(()=>f.Read(f.CloseReceipt)).Message);
 }
}
