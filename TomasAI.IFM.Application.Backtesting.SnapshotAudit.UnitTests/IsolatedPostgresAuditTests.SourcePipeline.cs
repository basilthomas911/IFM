using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventProjector;

public sealed partial class IsolatedPostgresAuditTests
{
    // Mirrors IsolatedIntegrationInfrastructure's credential owner: process-only,
    // serialized and restored; production configuration remains credential-free.
    sealed class SourceCredentialLease : IAsyncDisposable
    {
        static readonly SemaphoreSlim Gate = new(1,1);
        readonly Dictionary<string,string?> previous = new(StringComparer.Ordinal);
        public string BaseConnectionString { get; }
        SourceCredentialLease(string connectionString)
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            var credential = System.Text.Json.JsonSerializer.Serialize(new { userid=builder.Username, password=builder.Password });
            builder.Remove("Username");builder.Remove("Password");
            BaseConnectionString=builder.ConnectionString;
            try
            {
                foreach(var pair in new Dictionary<string,string> { ["DOTNET_ENVIRONMENT"]="Test", ["ASPNETCORE_ENVIRONMENT"]="Test", ["POSTGRES_TEST_KEY"]=credential })
                {
                    previous.Add(pair.Key,Environment.GetEnvironmentVariable(pair.Key));
                    Environment.SetEnvironmentVariable(pair.Key,pair.Value);
                }
            }
            catch
            {
                foreach(var pair in previous)Environment.SetEnvironmentVariable(pair.Key,pair.Value);
                throw;
            }
        }
        public static async ValueTask<SourceCredentialLease> AcquireAsync(string connectionString)
        {
            await Gate.WaitAsync();
            try { return new SourceCredentialLease(connectionString); }
            catch { Gate.Release();throw; }
        }
        public ValueTask DisposeAsync()
        {
            try { foreach(var pair in previous)Environment.SetEnvironmentVariable(pair.Key,pair.Value); }
            finally { Gate.Release(); }
            return ValueTask.CompletedTask;
        }
    }

    static EventSourceActorDbContext ActualSource(IDbConnectionSettings settings,EventLogPersistenceOptions? options=null)
    {
        var repositories=new Dictionary<Type,object>();var factory=new DbContextFactory(new DbContextResolver(type=>repositories[type]));
        var source=new EventSourceActorDbContext(settings,factory,NullLogger<DbProvider>.Instance,options);
        repositories.Add(typeof(IObjectRepository<EventSourceActorDbContext>),source);return source;
    }
    sealed class ActualDescriptorDelivery(IReadOnlyCollection<EventProjectionDescriptor> descriptors,EsDailyCommittedAuditReader originals,EventSourceActorDbContext source):IEsDailyCommittedAuditDelivery
    {
        public int Applied;
        public async ValueTask PublishAsync(DomainEventCollection committed,CancellationToken token=default)
        {
            foreach(var value in committed)
            {
                var audit=(EsDailyAuditEvent)value;var descriptor=descriptors.Single(d=>d.SourceEventType==audit.GetType());
                var revision=await originals.RevisionAsync(audit,token);var streamId=await source.GetEventStreamIdAsync(audit.AggregateId,token);
                var context=new ProjectionExecutionContext("EsDailyPrivateAuditFixture",audit.EventId,streamId,new EventProjectorEffectIdentity("EsDailyPrivateAuditFixture",audit.EventId,EventProjectorEffectKind.TargetProjection),Guid.NewGuid(),EventProjectionIdempotencyStrategy.NaturalKeyMutation,token,revision);
                await descriptor.ApplyAsync(audit,context);Applied++;
            }
        }
    }
    [IsolatedAuditPostgresFact]public async Task ExistingEventSourceAppendActualDescriptorsAndCommittedReaderRebuildIntegrateWithoutActors()
    {
        await using var connection=await Open();await using var credentials=await SourceCredentialLease.AcquireAsync(Environment.GetEnvironmentVariable("IFM_SNAPSHOT_AUDIT_TEST_CONNECTION")!);
        var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,credentials.BaseConnectionString,"System.Data.Postgres");
        await new EventSourceSchemaDb(settings,NullLogger<DbProvider>.Instance).CreateAllAsync();
        var schema=Schema();var replacement=Schema();await Create(connection,schema);await Create(connection,replacement);
        await using var source=ActualSource(settings);var transactions=new PostgresEventTransaction(settings);var originals=new EsDailyCommittedAuditReader(source.DbReader);
        var delivery=new ActualDescriptorDelivery(EsDailySnapshotAuditProjectionDescriptors.Create(transactions,Limits,schema,originals.RevisionAsync,originals),originals,source);
        var appender=new EsDailySnapshotAuditAppender(source.DbWriter,delivery);var fixture=SyntheticSource();
        foreach(var value in fixture.Events){var receipt=await appender.TryAppendAsync(value);Assert.True(receipt.Committed==true,receipt.FailureCategory);Assert.Null(receipt.FailureCategory);Assert.True(value.EventId>0);}
        Assert.Equal(fixture.Events.Length,delivery.Applied);Assert.Equal(fixture.Events.Length,await source.GetCommittedStreamVersionAsync(fixture.Events[0].AggregateId));
        var discovered=await originals.StreamsAsync("",256);Assert.Contains(fixture.Events[0].AggregateId,discovered);
        var rebuild=new EsDailySnapshotRebuild(transactions,originals,Limits,replacement);
        Assert.Equal(fixture.Events.Length,await rebuild.RebuildStreamAsync(fixture.Events[0].AggregateId,fixture.Events.Length));
        var left=await EsDailyProjectionComparison.ObserveReadOnlyAsync(transactions,schema);var right=await EsDailyProjectionComparison.ObserveReadOnlyAsync(transactions,replacement);
        var comparison=EsDailyProjectionComparison.Compare(left,right);Assert.True(comparison.Equivalent);Assert.True(comparison.Complete);
        Assert.Equal(1,await Count(connection,schema,"es_daily_strategy_signal_state"));Assert.Equal(5,await Count(connection,schema,"es_daily_strategy_operator_decision"));
        // These are actual event-store/SQL operations on synthetic NotExecuted facts;
        // no strategy actor, order, broker or application host was started.
    }
    [IsolatedAuditPostgresFact]public async Task ActualIndexesPayloadRefusalAndServerStatementBudgetAreEnforced()
    {
        await using var connection=await Open();await using var credentials=await SourceCredentialLease.AcquireAsync(Environment.GetEnvironmentVariable("IFM_SNAPSHOT_AUDIT_TEST_CONNECTION")!);
        var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,credentials.BaseConnectionString,"System.Data.Postgres");
        await new EventSourceSchemaDb(settings,NullLogger<DbProvider>.Instance).CreateAllAsync();var schema=Schema();await Create(connection,schema);
        await using(var command=new NpgsqlCommand("SELECT indexname FROM pg_indexes WHERE schemaname=$1",connection))
        {
            command.Parameters.AddWithValue(schema);var names=new HashSet<string>();await using var reader=await command.ExecuteReaderAsync();while(await reader.ReadAsync())names.Add(reader.GetString(0));
            Assert.Contains("es_daily_signal_trigger_idx",names);Assert.Contains("es_daily_signal_session_idx",names);Assert.Contains("es_daily_signal_group_idx",names);Assert.Contains("es_daily_operator_group_idx",names);
        }
        var limits=new EventLogPersistenceOptions{MaximumEventPayloadBytes=256,MaximumCommandPayloadBytes=1024,MaximumBatchBytes=1024};
        await using var source=ActualSource(settings,limits);var fixture=SyntheticSource();
        var error=await Assert.ThrowsAnyAsync<Exception>(()=>source.SaveEventsAsync(fixture.Events[0].AggregateId,fixture.Events[0].CommandId,new DomainEventCollection([fixture.Events[0]]),CancellationToken.None));
        Assert.Contains("payload",error.ToString(),StringComparison.OrdinalIgnoreCase);Assert.Equal(0,await source.GetCommittedStreamVersionAsync(fixture.Events[0].AggregateId));
        var transactionOwner=new PostgresEventTransaction(settings);
        var timeout=await Assert.ThrowsAsync<PostgresException>(()=>transactionOwner.ExecuteOnceAsync((transaction,token)=>transaction.ExecuteAsync("SELECT pg_sleep(1)",[],token,new PostgresQueryTimeout(TimeSpan.FromMilliseconds(50))),CancellationToken.None));
        Assert.Equal(PostgresErrorCodes.QueryCanceled,timeout.SqlState);
    }
}
