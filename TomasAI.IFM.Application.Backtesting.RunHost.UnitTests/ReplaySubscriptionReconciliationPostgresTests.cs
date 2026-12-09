using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplaySubscriptionReconciliationPostgresTests
{
    sealed class DedicatedPostgresFactAttribute : FactAttribute
    {
        public DedicatedPostgresFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_SUBSCRIPTION_RECONCILIATION_TEST_CONNECTION") is not {Length:>0})
                Skip="Requires a newly provisioned dedicated Backtesting subscription test database.";
        }
    }

    [DedicatedPostgresFact, Trait("Category","SelfContained")]
    public async Task OwningPostgresIntentJournalOutboxAndCompactionProofsCannotMistakeUnknownOrEmptyForReleased()
    {
        Assert.Equal("Backtesting",Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        var raw=Environment.GetEnvironmentVariable("IFM_SUBSCRIPTION_RECONCILIATION_TEST_CONNECTION")!;
        var connection=new NpgsqlConnectionStringBuilder(raw);
        Assert.Equal("127.0.0.1",connection.Host); Assert.Equal(15432,connection.Port);
        Assert.StartsWith("ifm_backtest_subscription_",connection.Database);
        var settings=new DbConnectionSettings();
        settings.Add(MarketDataServiceDbContext.MarketDataServiceDbConnection,raw,"System.Data.Postgres");
        settings.Add(EventSourceActorDbContext.EventSourceActorDbConnection,raw,"System.Data.Postgres");
        await new MarketDataServiceSchemaDb(settings,NullLogger<DbProvider>.Instance).CreateAllAsync();
        await new EventSourceSchemaDb(settings,NullLogger<DbProvider>.Instance).CreateAllAsync();
        var store=new DurableSubscriptionIntentStore(new MarketDataServiceDbContext(settings,NullLogger<DbProvider>.Instance));
        var journal=new PostgresCommittedBusinessEventJournal(settings);
        var reader=new ReplaySubscriptionReconciliation(store,journal,["WorkflowStrategyStateUpdatedEvent"]);
        string[] expected=["IntrinsicTimeWorkflow:11111111111111111111111111111111","TradeOrder:101.701.1.22222222222222222222222222222222","TradePosition:101.701.1.1.33333333333333333333333333333333"];
        Assert.False((await reader.CaptureAsync(expected,1,true,default)).Summary.Reconciled);
        async Task<DurableAuthorityMutation> Add(string source,string ownerType,string ownerId,string leg)
        {
            var snapshot=await store.ReadAsync("IFM","GLBX.MDP3");
            var request=new DurableAuthorityMutation("IFM","GLBX.MDP3",Guid.NewGuid(),Guid.NewGuid(),snapshot.Revision,source,1,Guid.NewGuid(),
                new(ownerType,ownerId,leg),DurableAuthorityStatus.Active,"ExplicitTestIntent",
                [new(Guid.NewGuid(),1,SubscriptionLeasePurpose.Position,new("Databento","GLBX.MDP3","ES20261218","mbp-1",SubscriptionAssetKind.Futures))],[]);
            Assert.Equal(DurableIntentResultCode.Committed,(await store.ApplyAsync(request)).Code); return request;
        }
        foreach(var source in expected)
        {
            var colon=source.IndexOf(':'); var active=await Add(source,source[..colon],source[(colon+1)..],"SelectedContracts");
            Assert.False((await reader.CaptureAsync(expected,1,true,default)).Summary.Reconciled);
            var unknown=active with{OperationId=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),ExpectedRevision=(await store.ReadAsync("IFM","GLBX.MDP3")).Revision,
                SourceVersion=2,SourceEventId=Guid.NewGuid(),Status=DurableAuthorityStatus.Unknown,Adds=[],ReasonCode="UnknownTest"};
            Assert.Equal(DurableIntentResultCode.Committed,(await store.ApplyAsync(unknown)).Code);
            Assert.True((await reader.CaptureAsync(expected,1,true,default)).Summary.UnknownAuthorities>0);
            var terminal=unknown with{OperationId=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),ExpectedRevision=(await store.ReadAsync("IFM","GLBX.MDP3")).Revision,
                SourceVersion=3,SourceEventId=Guid.NewGuid(),Status=DurableAuthorityStatus.Terminal,ReasonCode="ClosedTest"};
            Assert.Equal(DurableIntentResultCode.Committed,(await store.ApplyAsync(terminal)).Code);
        }
        // A later resident subscription causes legitimate terminal compaction.
        await Add("Resident:ES","Resident","ES","Baseline");
        var pending=await reader.CaptureAsync(expected,1,true,default);
        Assert.False(pending.Summary.Reconciled); Assert.True(pending.Summary.PendingOutbox>0);
        foreach(var item in await store.ReadPendingOutboxAsync("IFM","GLBX.MDP3",1000))
            Assert.True(await store.AcknowledgeOutboxAsync("IFM","GLBX.MDP3",item.TransitionId));
        var before=System.Text.Json.JsonSerializer.Serialize(await store.ReadAsync("IFM","GLBX.MDP3"));
        var result=await reader.CaptureAsync(expected,1,true,default);
        Assert.True(result.Summary.Reconciled,string.Join(";",result.Summary.Differences));
        Assert.Equal(3,result.Summary.ObservedBusinessAuthorities); Assert.Equal(3,result.TerminalCompactionProofs.Count);
        Assert.Single(result.Snapshot.Authorities); Assert.Equal("Resident",result.Snapshot.Authorities[0].Owner.WorkflowType);
        Assert.Equal(before,System.Text.Json.JsonSerializer.Serialize(await store.ReadAsync("IFM","GLBX.MDP3")));
        // Explicit pending original event/handoff receipts also reject; audit cannot ACK them.
        await using var db=new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(raw); await db.OpenAsync();
        const string pendingSql="""
            INSERT INTO event_name_id(eventname,eventtypename) VALUES('WorkflowStrategyStateUpdatedEvent','Synthetic.Pending.Event') RETURNING eventnameid;
            """;
        await using var name=new NpgsqlCommand(pendingSql,db); var nameId=Convert.ToInt32(await name.ExecuteScalarAsync());
        await using var insert=new NpgsqlCommand("INSERT INTO event_log(eventstreamid,eventnameid,streamversion,eventpayload,commandid,eventtimestamp) VALUES(9001,$1,1,$2,$3,'2026-11-04T14:33:00Z') RETURNING eventversion",db);
        insert.Parameters.AddWithValue(nameId); insert.Parameters.AddWithValue(new byte[]{0x80}); insert.Parameters.AddWithValue(Guid.NewGuid());
        var eventId=Convert.ToInt64(await insert.ExecuteScalarAsync());
        Assert.Equal(1,(await reader.CaptureAsync(expected,1,true,default)).Summary.PendingProjectionEvents);
        await using var receipt=new NpgsqlCommand("INSERT INTO business_subscription_projection_receipt(event_id,handoff_completed) VALUES($1,false)",db);
        receipt.Parameters.AddWithValue(eventId); await receipt.ExecuteNonQueryAsync();
        var handoff=await reader.CaptureAsync(expected,1,true,default);
        Assert.False(handoff.Summary.Reconciled); Assert.Equal(1,handoff.Summary.PendingHandoffs);
        Assert.Equal(0,handoff.Summary.PendingProjectionEvents);
        await journal.CompleteHandoffAsync(eventId,default);
        Assert.True((await reader.CaptureAsync(expected,1,true,default)).Summary.Reconciled);
        await journal.RejectAsync(eventId,"InvalidCommittedSource","Controlled original source quarantine",default);
        var rejected=await reader.CaptureAsync(expected,1,true,default);
        Assert.False(rejected.Summary.Reconciled);Assert.Equal(0,rejected.Summary.PendingProjectionEvents);
        Assert.Equal(0,rejected.Summary.PendingHandoffs);Assert.Equal(1,rejected.Summary.RejectedProjectionEvents);
        Assert.Equal(eventId,Assert.Single(rejected.RejectedSources).EventVersion);
        Assert.Equal(1,(await reader.CaptureAsync(expected,1,true,default)).Summary.RejectedProjectionEvents);
    }
}
