using MessagePack;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using Xunit;
namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;
public sealed class EsDailyExitEvidenceTests
{
 const string Legacy="3AAW2SQxMTExMTExMS0yMjIyLTMzMzMtNDQ0NC01NTU1NTU1NTU1NTXZJGFhYWFhYWFhLWJiYmItY2NjYy1kZGRkLWVlZWVlZWVlZWVlZa5sZWdhY3kvZml4dHVyZQGqRVMyMDI2MTIxOKJFU6VEYWlseQGnNjAwMC4yNdb/autIcNlAYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYQIE1v9q60hvnaChMKEwoTChMKEwoTChMAAAkACgnaChMKEwoTChMKEwoTChMAAAkACgoCrZJDAwMDAwMDAwLTAwMDAtMDAwMC0wMDAwLTAwMDAwMDAwMDAwMH3EAMA=";
 static EsDailyExecutionProposal Original()=>MessagePackSerializer.Deserialize<EsDailyExecutionProposal>(Convert.FromBase64String(Legacy));
 [Fact]public void Frozen_previous_package_proposal_keeps_original_commitment_and_missing_metadata()
 {
  var p=Original();Assert.Null(p.ExitEvidence);
  Assert.Equal("00c61990b0ca31edd54c463f3779fc23972f7d84cb37095695eb7d531f4d496c",EsDailyExecutionPayloadHash.Compute(p));
  Assert.Equal(EsDailyExecutionPayloadHash.Compute(p),EsDailyExecutionPayloadHash.Compute(MessagePackSerializer.Deserialize<EsDailyExecutionProposal>(MessagePackSerializer.Serialize(p))));
 }
 [Theory]
 [InlineData("PLAN.ES_DAILY.NATIVE_EXTENSION")][InlineData("PLAN.ES_DAILY.PRICE_TARGET")]
 [InlineData("PLAN.ES_DAILY.SESSION_FLATTEN")][InlineData("PLAN.ES_DAILY.TRAILING_DRAWDOWN")]
 [InlineData("PLAN.ES_DAILY.TRAILING_STOP")][InlineData("PLAN.ES_DAILY.DUAL_COST_FLOOR")]
 [InlineData("PLAN.ES_DAILY.DUAL_ENTRY_ATR")][InlineData("PLAN.ES_DAILY.DUAL_ENTRY_THRESHOLD")]
 [InlineData("PLAN.ES_DAILY.EXPONENTIAL_ENTRY_THRESHOLD")][InlineData("ENTRY.PROTECTION.HANDOFF_UNVERIFIED")]
 [InlineData("ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE")][InlineData("ENTRY.PROTECTION.LATE_FILL")]
 [InlineData("ENTRY.PROTECTION.RISK_EXCEEDED")][InlineData("ENTRY.PROTECTION.TARGET_PASSED")]
 [InlineData("RISK.SESSION_FLATTEN_RELEASE")][InlineData("RISK.CAPITAL_BUFFER_REDUCTION")]
 public void Actual_reason_is_committed_and_survives_normal_event_readback(string reason)
 {
  var p=Original() with{ExitEvidence=new(reason,1793804399000000000,124)};
  p=p with{PayloadHash=EsDailyExecutionPayloadHash.Compute(p)};
  var e=new EsDailyTradeExecutionChangedEvent{Proposal=p,IntentId=p.IntentId,Id=Guid.NewGuid(),AggregateId="controlled-close",Revision=7};
  var restored=EventLogMessagePackCodec.Shared.Deserialize<EsDailyTradeExecutionChangedEvent>(101,EventLogMessagePackCodec.Shared.Serialize(e));
  Assert.Equal(101,restored.EventId);Assert.Equal(e.Id,restored.Id);Assert.Equal(e.AggregateId,restored.AggregateId);
  Assert.Equal(p,restored.Proposal! with{RiskCalculationInput=p.RiskCalculationInput,Requirements=p.Requirements,IndependentlyDerivedRequirements=p.IndependentlyDerivedRequirements});
  Assert.Equal(p.ExitEvidence,restored.Proposal!.ExitEvidence);Assert.Equal(p.PayloadHash,EsDailyExecutionPayloadHash.Compute(restored.Proposal));
  Assert.NotEqual(p.PayloadHash,EsDailyExecutionPayloadHash.Compute(p with{ExitEvidence=p.ExitEvidence! with{Reason=reason+".DIFFERENT"}}));
  Assert.NotEqual(p.PayloadHash,EsDailyExecutionPayloadHash.Compute(p with{ExitEvidence=p.ExitEvidence! with{ObservedNs=p.ExitEvidence.ObservedNs+1}}));
  Assert.NotEqual(p.PayloadHash,EsDailyExecutionPayloadHash.Compute(p with{ExitEvidence=p.ExitEvidence! with{SourceOrdinal=null}}));
 }
 [Fact]public void Clock_or_protective_close_keeps_absent_source_ordinal_without_fabrication()
 {
  var p=Original() with{ExitEvidence=new("ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE",1793804399000000000,null)};
  p=p with{PayloadHash=EsDailyExecutionPayloadHash.Compute(p)};
  Assert.True(EsDailySubmissionInputSnapshot.TryFreeze(p,out var frozen));Assert.Null(frozen!.ExitEvidence!.SourceOrdinal);
  Assert.False(EsDailySubmissionInputSnapshot.TryFreeze(p with{ExitEvidence=p.ExitEvidence! with{SourceOrdinal=0}},out _));
  Assert.False(EsDailySubmissionInputSnapshot.TryFreeze(p with{ExistingTradeId=0},out _));
 }
 [Fact]public void Partial_reduction_carries_original_latched_reason_time_and_ordinal_through_rebound()
 {
  var now=new DateTime(2026,12,27,15,0,0,DateTimeKind.Utc);var policy=new EsDailyBufferedPositionPolicy(new());
  Assert.Equal(0,policy.Observe(47000,3,false,1,now,now.AddHours(1)));
  var actual=policy.LatchedReductionEvidence;Assert.NotNull(actual);Assert.Equal("RISK.CAPITAL_BUFFER_REDUCTION",actual.Reason);Assert.Equal(1,actual.SourceOrdinal);
  Assert.Equal(1,policy.Observe(60000,3,false,2,now.AddSeconds(1),now.AddHours(1)));Assert.Same(actual,policy.LatchedReductionEvidence);
  var p=Original() with{SignedQuantity=-1,ExitEvidence=actual};var restored=MessagePackSerializer.Deserialize<EsDailyExecutionProposal>(MessagePackSerializer.Serialize(p));
  Assert.Equal(-1,restored.SignedQuantity);Assert.Equal(actual,restored.ExitEvidence);
 }
}
