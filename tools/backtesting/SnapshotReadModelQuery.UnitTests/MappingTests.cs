using System.Text.Json;
using Ifm.SnapshotReadModelQuery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotReadModelQuery.UnitTests;
public sealed class MappingTests
{
    [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)]
    [InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
    public void AllTargetsKeepFiveActualExplanationsOpaqueIdentitiesAndIndependentDimensions(EsDailyStrategyCode target)
    {
        var f=new Fixture(target);var view=f.Map();Assert.Equal(f.Snapshot.Identity,view.Identity);
        Assert.Equal(5,view.Operators.Length);Assert.All(view.Operators,slot=>Assert.Equal("Observed",slot.ProjectionState));
        for(var i=0;i<5;i++){Assert.Equal(JsonSerializer.Serialize(f.Results[i],Fixture.Json),JsonSerializer.Serialize(view.Operators[i].ActualResult,Fixture.Json));Assert.Equal(f.Operators[i].ContentSha256,view.Operators[i].ContentSha256);}
        Assert.True(view.RiskApproved);Assert.Equal("NotObserved",view.Financial.ObservationState);Assert.Empty(view.Financial.ActualFinancialReceipts);
        Assert.Equal("NotDispatchedByProfile",view.Financial.HandoffDisposition);Assert.Equal("None",view.Financial.RecordedFinancialEffect);
        Assert.Equal("Finalized",view.Recording.ProjectionState);Assert.Equal("NotObserved",view.Recording.SourceCoverage);
        Assert.Equal("100",view.OriginalTime.SignalCreatedNs.Value!.ExactText);Assert.Equal("200",view.OriginalTime.ExchangeEventNs.Value!.ExactText);
    }
    [Fact]public void MissingOriginalTimeDoesNotBecomeExchangeProcessingAssignmentOrUnassigned()
    {
        var view=new Fixture(originalTime:false).Map();Assert.Equal(EsDailyFieldStatus.NotCaptured,view.OriginalTime.SignalCreatedNs.Status);
        Assert.Null(view.OriginalTime.SignalCreatedNs.Value);Assert.Equal("200",view.OriginalTime.ExchangeEventNs.Value!.ExactText);
        Assert.DoesNotContain("Unassigned",JsonSerializer.Serialize(view,Fixture.Json));
    }
    [Theory][InlineData(0)][InlineData(1)][InlineData(3)][InlineData(5)]
    public void PartialProjectionKeepsActualSlotsWithoutInventingNoTradeOrFinalization(int count)
    {
        var view=new Fixture(count:count,finalized:false).Map();Assert.Equal(5,view.Operators.Length);
        Assert.Equal(count,view.Operators.Count(s=>s.ActualResult is not null));Assert.Equal(5-count,view.Operators.Count(s=>s.ProjectionState=="NotObserved"));
        Assert.Equal("Partial",view.Recording.ProjectionState);Assert.False(view.Recording.FinalizationObserved);Assert.Null(view.ActualAggregate);
        Assert.All(view.Operators.Skip(count),slot=>Assert.Null(slot.ActualResult));Assert.Equal("NotObserved",view.Financial.ObservationState);
    }
    [Theory][InlineData("duplicate")][InlineData("order")][InlineData("hash")][InlineData("foreign")][InlineData("missing")]
    public void ExactEarlierStageReferencesAreRequired(string mutation)
    {
        var f=new Fixture();var r=f.Results[4];var p=r.PreviousResults;
        p=mutation switch{"duplicate"=>[p[0],p[0],p[2],p[3]],"order"=>[p[1],p[0],p[2],p[3]],"hash"=>[p[0] with{ContentSha256=new('f',64)},p[1],p[2],p[3]],"foreign"=>[p[0] with{DecisionId="other"},p[1],p[2],p[3]],_=>[p[0],p[1],p[2]]};
        f.Operators[4]=Fixture.Stored(r with{PreviousResults=p});Assert.Throws<InvalidDataException>(()=>f.Map());
    }
    [Theory][InlineData("hash")][InlineData("canonical")][InlineData("decision")][InlineData("snapshot")][InlineData("ordinal")]
    public void CorruptCanonicalOrIdentityRowsAreRejected(string mutation)
    {
        var f=new Fixture();var r=f.Operators[0];f.Operators[0]=mutation switch{
            "hash"=>r with{ContentSha256=new('f',64)},"canonical"=>r with{CanonicalBytes=[1,2,3]},"decision"=>r with{DecisionId="other"},
            "snapshot"=>Fixture.Stored(f.Results[0] with{SnapshotHash=new('f',64)}),_=>r with{Ordinal=6}};
        Assert.Throws<InvalidDataException>(()=>f.Map());
    }
    [Fact]public void FinalizationCannotConcealMissingOperatorRows(){var f=new Fixture();f.Operators.RemoveAt(4);Assert.Throws<InvalidDataException>(()=>f.Map());}
    [Fact]public void FinalizationCanonicalReferenceCannotBeSpoofed()
    {
        var f=new Fixture();var final=JsonSerializer.Deserialize<EsDailyStrategyEvaluationFinalized>(f.Row.FinalizedJson!,Fixture.Json)!;
        f.Row=f.Row with{FinalizedJson=JsonSerializer.Serialize(final with{TerminalResults=[..final.TerminalResults.Take(4),final.TerminalResults[0]]},Fixture.Json)};
        Assert.Throws<InvalidDataException>(()=>f.Map());
    }
    [Fact]public void DenormalizedLinksCannotOverrideActualResults(){var f=new Fixture();f.Row=f.Row with{OperatorLinksJson="{}"};Assert.Throws<InvalidDataException>(()=>f.Map());}
    [Fact]public void BestEffortMissingEarlierProjectionKeepsLaterActualDecisionsAndExplicitUnresolvedChain()
    {
        var f=new Fixture(finalized:false);f.Operators.RemoveAt(0);f.Row=f.Row with{OperatorLinksJson=Fixture.Links(f.Results.Skip(1))};
        var view=f.Map();Assert.Equal("NotObserved",view.Operators[0].ProjectionState);
        Assert.All(view.Operators.Skip(1),slot=>{Assert.Equal("ObservedPriorUnavailable",slot.ProjectionState);Assert.NotNull(slot.ActualResult);});
        Assert.False(view.Recording.FiveOperatorRowsObserved);Assert.Equal("Partial",view.Recording.ProjectionState);
        Assert.True(view.RiskApproved);Assert.Equal("NotObserved",view.Financial.ObservationState);
    }
    [Fact]public void UnknownSchemaCannotMasqueradeAsComplete(){var f=new Fixture();f.Operators[0]=Fixture.Stored(f.Results[0] with{Schema=new("EsDailyOperatorResult",Minor:1)});Assert.Throws<InvalidDataException>(()=>f.Map());}
    [Fact]public void ExactStoredFinancialReceiptsRemainReceiptsWithoutInferredSubmission()
    {
        var f=new Fixture();var final=JsonSerializer.Deserialize<EsDailyStrategyEvaluationFinalized>(f.Row.FinalizedJson!,Fixture.Json)!;
        var receipt=new EsDailySourceReceipt{EventId=EsDailyField<string>.Present("actual-owner-receipt-id")};
        f.Row=f.Row with{FinalizedJson=JsonSerializer.Serialize(final with{FinancialReceipts=[receipt]},Fixture.Json)};
        var view=f.Map();Assert.Equal("RecordedReceipts",view.Financial.ObservationState);Assert.Equal(receipt,Assert.Single(view.Financial.ActualFinancialReceipts));
        Assert.Equal("NotDispatchedByProfile",view.Financial.HandoffDisposition);Assert.True(view.RiskApproved);
    }
    [Fact]public void OversizedStoredRowsRejectWithoutCropping(){var f=new Fixture();f.Row=f.Row with{SnapshotJson=new(' ',Fixture.Bounds.MaximumRowBytes+1)};Assert.Throws<InvalidDataException>(()=>f.Map());}
}
