using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public class SnapshotProtectionEnvelopeTests
{
 const string Preserved=@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\w04\private\components\sp10-batch-fb3cd0a62cdc40b5b3d53bce519571ad\runtime\preserved";
 [Fact]public void Actual_recorded_prepared_envelopes_decode_without_legacy_accepted_or_ordinal_alias()
 {
  var files=Directory.GetFiles(Preserved,"prepared-*.risk-v1",SearchOption.AllDirectories);Assert.NotEmpty(files);var strategies=new HashSet<EsDailyStrategyCode>();
  foreach(var file in files){var bytes=File.ReadAllBytes(file);var original=EsDailySnapshotRiskInputCodec.Decode(bytes);var encoded=EsDailySnapshotRiskInputCodec.Encode(original);var prefix=System.Text.Encoding.ASCII.GetByteCount("IFM.ESDAILY.SNAPSHOT.RISK.v1\n");using var before=System.Text.Json.JsonDocument.Parse(bytes.AsMemory(prefix));using var after=System.Text.Json.JsonDocument.Parse(encoded.AsMemory(prefix));Assert.False(after.RootElement.TryGetProperty("protection",out _));Assert.Equal(EsDailyCanonical.Hash(EsDailyCanonical.FromJson(before.RootElement),EsDailySnapshotRiskInputCodec.Limits),EsDailyCanonical.Hash(EsDailyCanonical.FromJson(after.RootElement),EsDailySnapshotRiskInputCodec.Limits));var s=original.Snapshot;strategies.Add(s.Identity.StrategyCode);var candidate=EsDailyComposedCandidateCodec.Read(original.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));
   var proposal=new EsDailyExecutionProposal{IntentId=Guid.NewGuid(),DecisionId=original.TechnicalDecisionId,Strategy=(EsDailyExecutionPolicy)(int)s.Identity.StrategyCode,Contract=candidate.Contract,SignedQuantity=candidate.OrderDirection,SourceOrdinal=long.Parse(s.ObservationCut.Value!.SourceOrdinal.Value!.ExactText!),ValidUntilUtc=DateTime.UnixEpoch.AddTicks(candidate.ValidUntilNs/100),RiskCalculationInput=bytes};proposal=proposal with{PayloadHash=EsDailyExecutionPayloadHash.Compute(proposal)};
   var input=EsDailySnapshotProtectionInput.Read(proposal);Assert.Equal(candidate.TrailDistance,input.Candidate.TrailDistance);Assert.Equal(original.TechnicalDecisionId,input.Envelope.TechnicalDecisionId);
   var order=new BrokerOrderRequest("Controlled",BrokerEnvironment.Emulator,"original-order",Guid.NewGuid(),Guid.NewGuid(),BrokerOrderShape.FuturesOutright,false,[new(Guid.NewGuid(),candidate.Contract,candidate.OrderDirection,null,null,null,50)],0,0,0,.25m,proposal.ValidUntilUtc,"approval","reference",50000,500);
   var fill=new BrokerObservation{Kind=BrokerObservationKind.Execution,ObservationId=Guid.NewGuid(),AccountAlias=order.AccountAlias,BrokerOrderId=order.BrokerOrderId,ContractId=candidate.Contract,SignedQuantity=candidate.OrderDirection,Price=6000,OccurredAtUtc=proposal.ValidUntilUtc.AddSeconds(-1)};var fee=fill with{Kind=BrokerObservationKind.Commission,ObservationId=Guid.NewGuid(),Commission=1};input.ValidateActualFill(order,fill,fee);Assert.Throws<InvalidDataException>(()=>input.ValidateActualFill(order,fill with{BrokerOrderId="unrelated"},fee));Assert.Throws<InvalidDataException>(()=>input.ValidateActualFill(order,fill,fee with{Commission=-1}));
   Assert.Throws<InvalidDataException>(()=>EsDailySnapshotProtectionInput.Read(proposal with{DecisionId=Guid.NewGuid()}));
   var wrongScope=proposal with{Contract="ES19000101",PayloadHash=""};wrongScope=wrongScope with{PayloadHash=EsDailyExecutionPayloadHash.Compute(wrongScope)};Assert.Throws<InvalidDataException>(()=>EsDailySnapshotProtectionInput.Read(wrongScope));
   var fake=new EsDailyCommittedExitFrame(new(Guid.NewGuid(),input.Date,input.Candidate.Contract,"controlled"),Guid.NewGuid(),new(1,input.SignalNs,6000,1,false,1,false,0){OriginalNativeEpoch=Guid.NewGuid(),OriginalNativeOrdinal=input.NativeOrdinal,OriginalNativeObservationId=Guid.NewGuid()},Guid.NewGuid(),1);Assert.Throws<InvalidDataException>(()=>input.Bind(fake));
  }
  Assert.Equal(4,strategies.Count);
 }
 [Fact]public void Recognized_but_corrupt_snapshot_version_never_decodes_as_legacy(){var bytes=System.Text.Encoding.ASCII.GetBytes("IFM.ESDAILY.SNAPSHOT.RISK.v1\n{}");Assert.True(EsDailySnapshotRiskInputCodec.IsSnapshot(bytes));Assert.ThrowsAny<Exception>(()=>EsDailySnapshotRiskInputCodec.Decode(bytes));}
}
