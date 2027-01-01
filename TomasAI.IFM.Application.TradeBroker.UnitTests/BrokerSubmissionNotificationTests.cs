using MessagePack;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using Xunit;
namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class BrokerSubmissionNotificationTests
{
 static readonly DateTime Now=new(2026,12,14,15,0,0,DateTimeKind.Utc);
 static BrokerSubmissionContext Context()=>new(Guid.NewGuid(),"workflow-1","iti-42","Emulator",BrokerEnvironment.Emulator,
  "paper",Guid.NewGuid(),7,Guid.NewGuid(),"ES20270319",-4,Now,Guid.NewGuid());
 static BrokerAcknowledgedSubmissionReceipt Receipt(BrokerSubmissionContext context,bool accepted=true)=>
  new(accepted,context.OperationId,"ticket-123",context.BrokerOwnerEpoch,accepted?"Accepted":"Rejected",Now.AddMilliseconds(1));

 [Fact] public void ActualAcknowledgedReceiptGeneratesAcceptedEventWithExactOriginalCorrelation()
 {
  var context=Context();var actual=Assert.IsType<OrderSubmissionAcceptedEvent>(BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context),"receipt-1"));
  Assert.Equal(context,actual.Context);Assert.Equal("ticket-123",actual.BrokerOrderId);Assert.Equal("receipt-1",actual.EvidenceId);
  Assert.Equal(-4,actual.Context.SignedQuantity);Assert.NotEqual(Guid.Empty,actual.NotificationId);Assert.Equal(Now.AddMilliseconds(1),actual.OccurredAtUtc);
 }
 [Fact] public void BrokerRefusalIsDefiniteRejectionNotUnknown()
 {
  var context=Context();var actual=Assert.IsType<OrderSubmissionFailedEvent>(BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context,false),"receipt-2"));
  Assert.Equal(BrokerSubmissionFailureCertainty.DefiniteRejected,actual.Certainty);Assert.Equal("Rejected",actual.Code);Assert.Contains("Broker rejected",actual.Explanation);
 }
 [Theory] [InlineData("AcceptedForDispatch")] [InlineData("Pending")] [InlineData("Unresolved")] [InlineData("timeout")] [InlineData("AdmissionCompleted")]
 public void LocalDispatchPendingAndUnknownOutcomesCannotBecomeBrokerAcceptance(string outcome)
 {
  var actual=Assert.IsType<OrderSubmissionFailedEvent>(BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(Context(),outcome,"reason","local-id","evidence",Now.AddSeconds(1)));
  Assert.Equal(BrokerSubmissionFailureCertainty.OutcomeUnknown,actual.Certainty);Assert.Contains("remain blocked",actual.Explanation);
 }
 [Fact] public void DefinitePreBrokerNonDispatchIsNotClassifiedAsBrokerRejection()
 {
  var actual=Assert.IsType<OrderSubmissionFailedEvent>(BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(Context() with{OperationId=Guid.Empty,SignedQuantity=null},"Rejected","SessionNotReady",null,"attempt",Now));
  Assert.Equal(BrokerSubmissionFailureCertainty.DefiniteNotSubmitted,actual.Certainty);Assert.Null(actual.Context.SignedQuantity);
 }
 [Theory] [InlineData(0)] [InlineData(1)] [InlineData(2)]
 public void AcceptedWithoutTicketOperationOrQuantityRemainsUnknown(int missing)
 {
  var context=Context();var ticket="ticket";
  if(missing==0)ticket="";if(missing==1)context=context with{OperationId=Guid.Empty};if(missing==2)context=context with{SignedQuantity=null};
  var actual=Assert.IsType<OrderSubmissionFailedEvent>(BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,"Accepted","AcceptanceEvidenceIncomplete",ticket,"receipt",Now));
  Assert.Equal(BrokerSubmissionFailureCertainty.OutcomeUnknown,actual.Certainty);
 }
 [Fact] public void DifferentOperationCannotCompleteOriginalWaiter()
 {
  var context=Context();Assert.Throws<ArgumentException>(()=>BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context) with{OperationId=Guid.NewGuid()},"receipt"));
 }
 [Fact] public void DifferentBrokerOwnerEpochCannotCompleteOriginalWaiter()
 {
  var context=Context();Assert.Throws<ArgumentException>(()=>BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context) with{OwnerEpoch=8},"receipt"));
 }
 [Theory] [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)]
 public void InvalidOrMissingResponseContextIsRejected(int invalid)
 {
  var context=Context();context=invalid switch{
   0=>context with{RunId=Guid.Empty},1=>context with{OwnerGeneration=Guid.Empty},2=>context with{BrokerOwnerEpoch=-1},
   3=>context with{Environment=BrokerEnvironment.Unknown},4=>context with{WorkflowId=""},5=>context with{SourceEventId=""},
   6=>context with{Broker=""},7=>context with{AccountAlias=""},8=>context with{Contract=""},_=>context with{RequestedAtUtc=DateTime.SpecifyKind(Now,DateTimeKind.Unspecified)}};
  Assert.Throws<ArgumentException>(()=>BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,"Accepted","reason","ticket","evidence",Now));
 }
 [Fact] public void ResponseCannotPredateRequest()
 {
  Assert.Throws<ArgumentException>(()=>BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(Context(),"Accepted","reason","ticket","evidence",Now.AddTicks(-1)));
 }
 [Fact] public void UnknownFailureHasExplicitCodeWhenCategoryMissing()
 {
  var actual=Assert.IsType<OrderSubmissionFailedEvent>(BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(Context(),"Unresolved","",null,"evidence",Now));
  Assert.Equal("BrokerSubmission.RESPONSE_UNKNOWN",actual.Code);
 }
 [Theory] [InlineData(true)] [InlineData(false)]
 public void NotificationUnionRoundTripsThroughBinaryMessagePack(bool accepted)
 {
  var context=Context();var actual=BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context,accepted),"receipt");
  var bytes=MessagePackSerializer.Serialize<IBrokerSubmissionNotification>(actual);
  var restored=MessagePackSerializer.Deserialize<IBrokerSubmissionNotification>(bytes);
  Assert.Equal(actual,restored);Assert.Equal(context,restored.Context);
 }
 [Fact] public void LateAcceptedTicketResolvesUnknownButCannotBeUndoneOrPublishedTwice()
 {
  var context=Context();
  var unknown=BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,"Unresolved","Timeout",null,"deadline",Now);
  var accepted=BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context),"actual-receipt");
  Assert.True(BrokerSubmissionOutcomeNotifications.CanAdvance(null,unknown));
  Assert.True(BrokerSubmissionOutcomeNotifications.CanAdvance(unknown,accepted));
  Assert.False(BrokerSubmissionOutcomeNotifications.CanAdvance(accepted,accepted));
  Assert.False(BrokerSubmissionOutcomeNotifications.CanAdvance(accepted,unknown));
  Assert.False(BrokerSubmissionOutcomeNotifications.CanAdvance(unknown,unknown));
 }
 [Fact] public void DefinitiveRejectionCannotBeSilentlyReplacedByContradictoryAcceptance()
 {
  var context=Context();var refused=BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context,false),"refused");
  var accepted=BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,Receipt(context),"accepted");
  Assert.False(BrokerSubmissionOutcomeNotifications.CanAdvance(refused,accepted));
 }

}
