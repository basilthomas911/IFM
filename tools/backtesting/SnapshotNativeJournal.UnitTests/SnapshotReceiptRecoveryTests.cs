using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
public class SnapshotReceiptRecoveryTests
{
 [Theory][InlineData("Accepted")][InlineData("Refused")][InlineData("WrongOwner")][InlineData("WrongEvaluation")]
 public async Task Unprotected_collector_input_cannot_be_upgraded_to_a_financial_recovery_receipt(string variant)
 {
  var file=Directory.GetFiles(@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\w04\private\components\sp10-batch-fb3cd0a62cdc40b5b3d53bce519571ad\runtime\preserved","prepared-*.risk-v1",SearchOption.AllDirectories)[0];var bytes=File.ReadAllBytes(file);var envelope=EsDailySnapshotRiskInputCodec.Decode(bytes);var s=envelope.Snapshot;var candidate=EsDailyComposedCandidateCodec.Read(envelope.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));
  var grant=new EsDailyExecutionGrant{GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),AccountAlias="Controlled",Lane="Emulator/Controlled/ES/Daily",PortfolioId=1,FundId=2,PolicyHash="original-policy"};var receipt=Guid.NewGuid();
  var proposal=new EsDailyExecutionProposal{IntentId=Guid.NewGuid(),DecisionId=envelope.TechnicalDecisionId,Strategy=(EsDailyExecutionPolicy)(int)s.Identity.StrategyCode,Contract=candidate.Contract,SignedQuantity=candidate.OrderDirection,SourceOrdinal=long.Parse(s.ObservationCut.Value!.SourceOrdinal.Value!.ExactText!),ValidUntilUtc=DateTime.UnixEpoch.AddTicks(candidate.ValidUntilNs/100),RiskCalculationInput=bytes,PolicyHash=grant.PolicyHash,ConsumptionKey=$"{grant.GrantId:N}/snapshot/{envelope.EvaluationId}"};proposal=proposal with{PayloadHash=EsDailyExecutionPayloadHash.Compute(proposal)};
  var stream=EsDailyTradeExecutionCommandState.SourceStream(grant.Lane);var hold=new EsDailyExecutionHold(proposal.IntentId,proposal.ConsumptionKey,proposal.PayloadHash,3,4,false,proposal.SignedQuantity,EsDailySubmissionDisposition.Accepted,proposal.DecisionId);
  var reserved=new EsDailyTradeExecutionChangedEvent{Id=Guid.NewGuid(),CommandId=receipt,AggregateId=stream,Revision=1,OwnerGeneration=grant.OwnerGeneration,Transition=EsDailyExecutionTransition.Reserved,Hold=hold,Proposal=proposal};var outcome=reserved with{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),Revision=2,IntentId=proposal.IntentId,Proposal=null,Transition=variant=="Refused"?EsDailyExecutionTransition.Refused:EsDailyExecutionTransition.Accepted,BrokerOrderId="ESD/1/2/3/4",OwnerGeneration=variant=="WrongOwner"?Guid.NewGuid():grant.OwnerGeneration};
  EventStreamReadModel Row(EsDailyTradeExecutionChangedEvent e)=>new(){EventVersion=e.Revision,StreamVersion=e.Revision,EventTypeName=e.GetType().AssemblyQualifiedName!,EventData=EventLogMessagePackCodec.Shared.Serialize(e)};
  var reads=Substitute.For<IEventSourceActorDbReadContext>();reads.FindAggregateEventsAsync(stream,receipt,Arg.Any<CancellationToken>()).Returns(new[]{Row(reserved)});reads.GetCommittedStreamVersionAsync(stream,Arg.Any<CancellationToken>()).Returns(2L);reads.ReadAggregateCheckpointWindowAsync(stream,stream+".Snapshot",Arg.Any<CancellationToken>(),2,long.MaxValue,1).Returns(new AggregateCheckpointWindow(2,[new(2,AggregateCheckpointRowKind.SourceEvent,0,Row(outcome))]));
  var date=DateOnly.Parse(s.InstrumentSession.Value!.ValueDate.Value!);var route=new EsDailyPaperRoute(grant,null!,[],new(Guid.NewGuid(),date,candidate.Contract,"Controlled"),default!,1,TimeProvider.System,sources:reads);
  await Assert.ThrowsAsync<InvalidDataException>(()=>route.RecoverSnapshotReceiptAsync(receipt,proposal.DecisionId,variant=="WrongEvaluation"?"wrong":envelope.EvaluationId,default));
 }
}
