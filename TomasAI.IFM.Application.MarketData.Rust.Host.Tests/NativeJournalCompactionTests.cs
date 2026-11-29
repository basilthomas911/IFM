using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Rust.Host;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using Xunit;

public sealed class NativeJournalCompactionTests
{
    static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public async Task Cancellation_proof_is_bound_to_frozen_snapshot_revision_and_prior_business_owner()
    {
        var store = Substitute.For<IDurableSubscriptionIntentStore>();
        var plans = Substitute.For<ICompositionRoutePlanStore>();
        store.ReadAsync("IFM", "GLBX.MDP3", Arg.Any<CancellationToken>()).Returns(new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",3,[]));
        var owner = new DurableSubscriptionOwner("TradeOrder","101.703.4501","SelectedContracts");
        var proof = new DurableCompactionProof("order-4501",2,Guid.NewGuid(),new string('a',64));
        store.ReadCompactionProofsAsync("IFM","GLBX.MDP3",3,
            Arg.Is<IReadOnlyList<DurableCompactionRequest>>(rows => rows.Count==1 && rows[0].SourceId==proof.SourceId && rows[0].Owner==owner),Arg.Any<CancellationToken>())
            .Returns(new[] {proof});
        var facts = new NativeJournalFacts(store,plans);
        using var header = JsonDocument.Parse(await facts.ReadAsync(Input(new {authority="IFM",dataset="GLBX.MDP3"}),default));
        var id = header.RootElement.GetProperty("id").GetString();
        using var response = JsonDocument.Parse(await facts.ReadAsync(Input(new {snapshot=id,proof_sources=new[]{new {id=proof.SourceId,workflow_type=owner.WorkflowType,workflow_id=owner.WorkflowId,leg_id=owner.LegId}}}),default));
        Assert.Equal(3,response.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal(id,response.RootElement.GetProperty("snapshot").GetString());
        var row = response.RootElement.GetProperty("proofs")[0];
        Assert.Equal(proof.SourceId,row[0].GetString()); Assert.Equal(2,row[1].GetInt64());
        Assert.Equal(proof.SourceEventId.ToString("N"),row[2].GetString());
        Assert.Equal(owner.WorkflowId,row[5].GetString());
        store.ReadCompactionProofsAsync("IFM","GLBX.MDP3",3,Arg.Any<IReadOnlyList<DurableCompactionRequest>>(),Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<DurableCompactionProof>>>(_=>throw new InvalidOperationException("Committed source was superseded by a newer handoff"));
        using var raced = JsonDocument.Parse(await facts.ReadAsync(Input(new {snapshot=id,proof_sources=new[]{new {id=proof.SourceId,workflow_type=owner.WorkflowType,workflow_id=owner.WorkflowId,leg_id=owner.LegId}}}),default));
        Assert.True(raced.RootElement.GetProperty("superseded").GetBoolean());
        await Assert.ThrowsAsync<InvalidDataException>(()=>facts.ReadAsync(Input(new {snapshot="untrusted",proof_sources=new[]{new {id="order-4501"}}}),default));
    }
}
