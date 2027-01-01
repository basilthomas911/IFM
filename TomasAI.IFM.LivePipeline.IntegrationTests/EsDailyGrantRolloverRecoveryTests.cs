using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class EsDailyGrantRolloverRecoveryTests
{
    sealed class History
    {
        public static readonly DateTime Now=new(2026,12,18,17,0,0,DateTimeKind.Utc);
        public readonly EsDailyExecutionGrant Previous=new(){GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),PortfolioId=101,FundId=701,BookId=1,
            GrantRevision=1,CommittedEventId=1,AuthorityEpoch=1,AccountAlias="paper",Lane="Emulator/paper/ES/Daily",ExactContract="ES20261218",
            PolicyHash=new('a',64),ValidUntilUtc=Now.AddHours(1),MaximumConsumedIntents=1000,AvailableCash=10000,InitialAccountCash=10000,
            Envelope=new(){GrossContracts=1,PositionSlots=1}};
        public readonly EsDailyExecutionGrant Next;
        public readonly EsDailyTradeExecutionCheckpointEvent Old;
        public readonly List<EsDailyTradeExecutionChangedEvent> Committed=[];
        public EsDailyStandingGrantRetiredEvent? Retirement;
        public int Reads,Commits;
        public string Stream=>EsDailyTradeExecutionCommandState.SourceStream(Previous.Lane);
        public History()
        {
            Next=Previous with{GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),ExactContract="ES20270319",GrantRevision=3,CommittedEventId=3};
            Old=new(){Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),AggregateId=Stream,SourceRevision=10,OwnerGeneration=Previous.OwnerGeneration,
                Grant=Previous,BrokerOwnerEpoch=5,Holds=[],Consumed=new(){["old-consumption"]=new('b',64)},Exposure=new(){BrokerOwnerEpoch=5,SnapshotRevision=30,ObservedAtUtc=Now,SignedPosition=0,CoverageComplete=true}};
            Retirement=new(){Id=Guid.NewGuid(),EventId=2,RetirementIntentId=Guid.NewGuid(),PortfolioId=101,Grant=Previous,FinancialRevision=2,BrokerOwnerEpoch=6,BrokerCommitRevision=40};
        }
        public EsDailyTradeExecutionCommandState Load(){var s=new EsDailyTradeExecutionCommandState();s.RestoreCommitted(Stream,Old,Committed,10+Committed.Count);return s;}
        public Task Commit(PrepareEsDailyExecutionGrantCommand command,CancellationToken _)
        {
            var s=Load();if(!command.Execute(s,Now,TimeSpan.FromSeconds(2)).Success)throw new InvalidDataException("CommittedRetirementRequired");
            Committed.AddRange(s.DetachChanges().Cast<EsDailyTradeExecutionChangedEvent>());Commits++;return Task.CompletedTask;
        }
        public Task<EsDailyStandingGrantRetiredEvent?> Read(EsDailyExecutionGrant previous,CancellationToken _){Assert.Equal(Previous,previous);Reads++;return Task.FromResult(Retirement);}
        public Task<EsDailyTradeExecutionCheckpointEvent?> Prepare(Func<PrepareEsDailyExecutionGrantCommand,CancellationToken,Task>? commit=null,Func<CancellationToken,Task<EsDailyTradeExecutionCommandState>>? reload=null)
            =>EsDailyGrantRecoveryCheckpoint.PrepareAsync(Next,Load(),Now,Read,commit??Commit,reload??(_=>Task.FromResult(Load())),CancellationToken.None);
        public BrokerSubmissionRecovery Fence()=>new("paper",8,2,50,50,new("paper","USD",10000,10000,true,true,2,Now,[]){SourceSequence=50},[],[],[],[]);
    }
    [Fact] public async Task Old_checkpoint_stays_intact_and_new_cut_normalizes_after_committed_retirement()
    {
        var h=new History();var bytes=MessagePackSerializer.Serialize(h.Old);
        Assert.Throws<InvalidDataException>(()=>EsDailyBrokerRecoveryNormalizer.Normalize(h.Next,h.Fence(),Guid.NewGuid(),h.Old));
        var cut=await h.Prepare();Assert.Equal(h.Next.GrantId,cut!.Grant!.GrantId);Assert.Equal(11,cut.SourceRevision);Assert.Empty(cut.Consumed);
        var recovered=EsDailyBrokerRecoveryNormalizer.Normalize(h.Next,h.Fence(),Guid.NewGuid(),cut);Assert.Equal(h.Next,recovered.Grant);Assert.True(recovered.CompleteHistoryAndOldOwnerExcluded);
        Assert.Equal(bytes,MessagePackSerializer.Serialize(h.Old));Assert.Single(h.Old.Consumed);Assert.Single(h.Committed);Assert.Equal(1,h.Reads);
    }
    [Fact] public async Task Crash_after_prepare_commit_resumes_shared_lane_without_second_prepare_or_lost_revision()
    {
        var h=new History();await Assert.ThrowsAsync<IOException>(()=>h.Prepare(async(c,t)=>{await h.Commit(c,t);throw new IOException("lost reply after durable prepare");}));
        var cut=await h.Prepare();Assert.Equal(11,cut!.SourceRevision);Assert.Equal(h.Next,cut.Grant);Assert.Equal(1,h.Commits);Assert.Equal(1,h.Reads);Assert.Single(h.Committed);
    }
    [Theory][InlineData(false)][InlineData(true)] public async Task Missing_or_foreign_retirement_cannot_clear_old_history(bool foreign)
    {
        var h=new History();h.Retirement=foreign?h.Retirement! with{Grant=h.Previous with{OwnerGeneration=Guid.NewGuid()}}:null;
        await Assert.ThrowsAsync<InvalidDataException>(()=>h.Prepare());Assert.Empty(h.Committed);Assert.Equal(h.Previous,h.Load().Grant);Assert.Single(h.Load().Consumed);
    }
    [Fact] public async Task Stale_readback_is_not_accepted_as_a_new_grant_checkpoint()
    {
        var h=new History();var original=h.Load();await Assert.ThrowsAsync<InvalidDataException>(()=>h.Prepare(reload:_=>Task.FromResult(original)));Assert.Single(h.Committed);Assert.Equal(h.Next,h.Load().Grant);
    }
}
