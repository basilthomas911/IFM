using MessagePack;
using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyQuantityPolicyTests
{
    static readonly DateTime Now = EsDailyExecutionStateTests.Fixture.Now;
    [Fact] public void LegacyAuthorityRemainsOneContractAndOmitsNewPolicyFromCanonicalJson()
    {
        var f=new EsDailyExecutionStateTests.Fixture();
        Assert.True(EsDailyQuantityModel.ValidQuantity(f.Grant,1));Assert.False(EsDailyQuantityModel.ValidQuantity(f.Grant,2));
        Assert.DoesNotContain("CapitalPolicy",JsonSerializer.Serialize(f.Grant));
        Assert.Null(MessagePackSerializer.Deserialize<EsDailyExecutionGrant>(MessagePackSerializer.Serialize(f.Grant)).CapitalPolicy);
    }
    [Theory][InlineData(1,true)][InlineData(15,true)][InlineData(16,false)][InlineData(0,false)]
    public void QuantityBoundIsCommittedPolicyNotCallerPreference(int quantity,bool valid)
    {
        var f=new Fixture();Assert.Equal(valid,EsDailyQuantityModel.ValidQuantity(f.Grant,quantity));
        Assert.False(EsDailyQuantityModel.ValidGrant(f.Grant with{CapitalPolicy=new(){MaximumContracts=100}}));
    }
    [Fact] public void FifteenToFourteenRetainsOwnerBlocksOpeningAndThenFourteenToZeroReleasesExposure()
    {
        var f=new Fixture();var opening=f.Proposal(15);Assert.True(f.Open(opening).Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        var gen=Guid.NewGuid();Assert.True(f.Adopt(2,15,gen,[opening.IntentId]).Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        var close=f.Close(-1,gen,2);Assert.True(close.Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        Assert.False(f.Adopt(3,0,Guid.Empty,[close.Proposal!.IntentId]).Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        Assert.True(f.Adopt(3,14,gen,[close.Proposal.IntentId]).Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        Assert.Equal(14,f.State.AdmissionView.SignedPosition);
        Assert.False(EsDailyExecutionModel.ComputeAdmission(f.State,f.Proposal(1) with{SnapshotRevision=3},f.Generation,false,Now,TimeSpan.FromSeconds(2)).Accepted);
        var last=f.Close(-14,gen,3);Assert.True(last.Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        Assert.True(f.Adopt(4,0,Guid.Empty,[last.Proposal!.IntentId]).Execute(f.State,Now,TimeSpan.FromSeconds(2)).Success);
        Assert.Empty(f.State.Holds);Assert.Equal(0,f.State.AdmissionView.SignedPosition);
        Assert.True(EsDailyExecutionModel.ComputeAdmission(f.State,f.Proposal(1) with{SnapshotRevision=4},f.Generation,false,Now,TimeSpan.FromSeconds(2)).Accepted);
    }
    [Theory][InlineData(15,-1,true)][InlineData(15,-15,true)][InlineData(15,-16,false)][InlineData(15,1,false)][InlineData(-15,1,true)][InlineData(-15,16,false)]
    public void ReductionNeverAddsOrReversesExposure(int position,int delta,bool expected)=>Assert.Equal(expected,EsDailyQuantityModel.Reduces(position,delta));
    [Theory][InlineData(15,-1)][InlineData(-15,1)]
    public void SplitClosingBasisPreservesOriginalRemainingEntryEconomics(int opened,int reduced)
    {
        var b=new EsDailyFillBasis();b.Open(1,opened,6000m);
        var first=b.Close(1,reduced);Assert.Equal(Math.Sign(opened)*300000m,first);
        Assert.Equal(opened+reduced,b.Remaining(1)!.Value.Quantity);
        Assert.Equal(Math.Sign(opened)*4200000m,b.Remaining(1)!.Value.Notional);
        var last=b.Close(1,-(opened+reduced));Assert.Equal(opened*6000m*50m,first+last);Assert.Null(b.Remaining(1));
        Assert.Throws<InvalidOperationException>(()=>b.Close(1,reduced));
    }
    [Fact] public void SizingRespectsPublishedLossAndEveryReservedScopeBeforeProposingQuantity()
    {
        var f=new Fixture();var unit=f.Proposal(1).Requirements;
        Assert.Equal(15,EsDailyQuantityModel.SizeWithinAuthority(f.Grant,250000,unit,100000));
        Assert.Equal(2,EsDailyQuantityModel.SizeWithinAuthority(f.Grant,250000,unit,unit.LossCharge*2));
        Assert.Equal(0,EsDailyQuantityModel.SizeWithinAuthority(f.Grant with{Envelope=f.Grant.Envelope with{Exposures=[]}},250000,unit,100000));
    }
    [Fact] public void WarningReserveAndCostAwareSizingFollowApprovedNumbers()
    {
        var p=new EsDailyCapitalPolicy();Assert.Equal(3,EsDailyQuantityModel.Size(p,50000m,15));Assert.Equal(15,EsDailyQuantityModel.Size(p,250000m,15));
        Assert.False(EsDailyQuantityModel.NeedsReduction(p,3*(15750m+14.69m),3));
        Assert.True(EsDailyQuantityModel.NeedsReduction(p,3*(15750m+14.69m)-.01m,3));
        Assert.Equal(2,EsDailyQuantityModel.Retain(p,47000m,3));
    }
    sealed class Fixture
    {
        readonly EsDailyExecutionStateTests.Fixture seed=new();
        internal readonly Guid Generation=Guid.NewGuid();internal readonly EsDailyTradeExecutionCommandState State=new();internal readonly EsDailyExecutionGrant Grant;
        internal Fixture()
        {
            var envelope=Requirements(15);
            Grant=seed.Grant with{OwnerGeneration=Generation,CapitalPolicy=new(),Envelope=envelope,AvailableCash=250000m,InitialAccountCash=250000m,
                Limits=envelope.Exposures.Select(e=>new CapacityLimit(e.ScopeKind,e.ScopeKey,e.Measure,e.Unit,e.Amount)).ToArray()};
            var arm=new ArmEsDailyExecutionCommand{CommandId=Guid.NewGuid(),EntityId=new(Grant.Lane),OwnerGeneration=Generation,Grant=Grant,BrokerOwnerEpoch=1,RecoveryCommitRevision=1};
            Assert.True(arm.Execute(State,Now,TimeSpan.FromSeconds(2)).Success);Assert.True(Adopt(1,0,Guid.Empty,[]).Execute(State,Now,TimeSpan.FromSeconds(2)).Success);
        }
        CapacityRequirements Requirements(int q)
        {
            var r=seed.Requirements with{GrossContracts=q,MarginFunding=16500m*q,FeeReserve=29.38m*q,LossCharge=1750m*q,MarginRequirement=1450m*q,GrossNotional=5000m*q,
                Exposures=seed.Requirements.Exposures.Select(e=>e with{Amount=e.Measure switch{CapacityMeasure.GrossContracts=>q,CapacityMeasure.PositionSlots=>1,CapacityMeasure.SettlementCash=>16529.38m*q,CapacityMeasure.LossCharge=>1750m*q,CapacityMeasure.Margin=>1450m*q,CapacityMeasure.GrossNotional=>5000m*q,_=>e.Amount}}).ToArray(),ContentHash=""};
            return r with{ContentHash=CapacityAdmissionModel.Hash(r)};
        }
        internal EsDailyExecutionProposal Proposal(int q)=>seed.Proposal() with{SignedQuantity=q,Requirements=Requirements(q),IndependentlyDerivedRequirements=Requirements(q),PolicyHash=Grant.PolicyHash};
        internal SubmitEsDailyOpeningCommand Open(EsDailyExecutionProposal p)=>seed.Opening(p) with{OwnerGeneration=Generation};
        internal AdoptEsDailyExposureEvidenceCommand Adopt(long rev,int q,Guid gen,Guid[] covered)=>seed.Exposure(rev,covered) with{OwnerGeneration=Generation,Evidence=seed.Exposure(rev,covered).Evidence! with{SignedPosition=q,PositionGeneration=gen,TradeId=q==0?0:10,Contract=q==0?"":Grant.ExactContract,ConfirmedCash=250000m}};
        internal SubmitEsDailyClosingCommand Close(int q,Guid gen,long rev)=>new(){CommandId=Guid.NewGuid(),EntityId=new(Grant.Lane),OwnerGeneration=Generation,OrderId=20+(int)rev,TradeId=10,
            Subject=new(ActorType.Command,SubmitEsDailyClosingCommand.Actor,SubmitEsDailyClosingCommand.Verb,Grant.Lane),Proposal=seed.Proposal() with{SignedQuantity=q,SnapshotRevision=rev,ExistingTradeId=10,PositionGeneration=gen,PolicyHash=Grant.PolicyHash}};
    }
}
