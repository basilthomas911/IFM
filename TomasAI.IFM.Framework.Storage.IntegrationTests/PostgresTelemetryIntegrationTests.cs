using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Npgsql;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.IntegrationTesting;

namespace TomasAI.IFM.Framework.Storage.IntegratedTests;

public sealed class PostgresTelemetryIntegrationTests : IAsyncLifetime
{
    readonly IsolatedIntegrationInfrastructure infrastructure = new("postgresotel", includeCql: false);
    string ConnectionString => new NpgsqlConnectionStringBuilder(infrastructure.PostgresConnectionString)
    { Username = infrastructure.PostgresUser, Password = infrastructure.PostgresPassword }.ConnectionString;
    public Task InitializeAsync() => infrastructure.StartAsync();
    public Task DisposeAsync() => infrastructure.DisposeAsync().AsTask();
    sealed class Capture : IDisposable
    {
        public ConcurrentQueue<Activity> Spans { get; } = new();
        public ConcurrentQueue<(string Name,double Value)> Metrics { get; } = new();
        readonly ActivityListener listener;
        readonly MeterListener meters;
        public static readonly ActivitySource Root = new("IFM.Postgres.Test");
        public Capture()
        {
            listener = new() { ShouldListenTo = source => source.Name is PostgresTelemetry.SourceName or "IFM.Postgres.Test",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity => Spans.Enqueue(activity) };
            ActivitySource.AddActivityListener(listener);
            meters = new() { InstrumentPublished = (instrument, owner) => { if(instrument.Meter.Name==PostgresTelemetry.MeterName)owner.EnableMeasurementEvents(instrument); } };
            meters.SetMeasurementEventCallback<double>((instrument,value,_,_)=>Metrics.Enqueue((instrument.Name,value))); meters.Start();
        }
        public void Dispose() { meters.Dispose(); listener.Dispose(); }
    }
    static async Task Sql(NpgsqlConnection connection, string text, NpgsqlTransaction? transaction = null)
    { await using var command = new NpgsqlCommand(text, connection, transaction); await command.ExecuteNonQueryAsync(); }

    [Fact]
    public async Task Commit_span_covers_the_actual_deferred_server_wait_and_keeps_causal_context()
    {
        using var capture = new Capture(); using var root = Capture.Root.StartActivity("commit-test")!;
        var connection = new NpgsqlConnection(ConnectionString);
        await using var connectionLifetime = connection.TrackDisposal(); await connection.OpenInstrumentedAsync();
        await Sql(connection, "CREATE TABLE commit_probe(id integer PRIMARY KEY); CREATE FUNCTION commit_delay() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM pg_sleep(0.15); RETURN NEW; END $$; CREATE CONSTRAINT TRIGGER delayed_commit AFTER INSERT ON commit_probe DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION commit_delay();");
        var transaction = await connection.BeginInstrumentedTransactionAsync();
        await using (transaction.TrackDisposal())
        {
            await Sql(connection, "INSERT INTO commit_probe VALUES(1)", transaction);
            var timer = Stopwatch.StartNew(); await transaction.CommitInstrumentedAsync(); timer.Stop();
            var commit = Assert.Single(capture.Spans, x => x.OperationName == "postgresql.transaction.commit");
            Assert.True(commit.Duration.TotalMilliseconds >= 120, $"Commit span missed server wait: {commit.Duration}");
            Assert.True(commit.Duration <= timer.Elapsed + TimeSpan.FromMilliseconds(10));
            Assert.Equal(root.TraceId, commit.TraceId); Assert.Equal(root.SpanId, commit.ParentSpanId);
            Assert.Equal("committed", commit.GetTagItem("ifm.postgres.outcome"));
        }
        var begin = Assert.Single(capture.Spans, x=>x.OperationName=="postgresql.transaction.begin");
        var dispose = Assert.Single(capture.Spans, x=>x.OperationName=="postgresql.transaction.dispose");
        Assert.Equal(begin.GetTagItem("ifm.transaction.id"), dispose.GetTagItem("ifm.transaction.id"));
        Assert.Equal(true, dispose.GetTagItem("ifm.transaction.explicit_completion_confirmed"));
        Assert.Contains(capture.Metrics, x=>x.Name=="ifm.postgres.operation.duration"&&x.Value>=120);
        Assert.DoesNotContain(capture.Spans.SelectMany(x=>x.TagObjects), tag=>tag.Key.Contains("password",StringComparison.OrdinalIgnoreCase)||tag.Key.Contains("connection_string",StringComparison.OrdinalIgnoreCase));
    }
    [Fact]
    public async Task Rejected_deferred_commit_retains_original_exception_and_reports_failure()
    {
        using var capture = new Capture(); using var root = Capture.Root.StartActivity("failed-commit")!;
        var connection=new NpgsqlConnection(ConnectionString);await using var c=connection.TrackDisposal();await connection.OpenInstrumentedAsync();
        await Sql(connection,"CREATE TABLE unique_probe(id integer, CONSTRAINT uq UNIQUE(id) DEFERRABLE INITIALLY DEFERRED)");
        var transaction=await connection.BeginInstrumentedTransactionAsync();await using var t=transaction.TrackDisposal();
        await Sql(connection,"INSERT INTO unique_probe VALUES(1),(1)",transaction);
        var error=await Assert.ThrowsAsync<PostgresException>(()=>transaction.CommitInstrumentedAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation,error.SqlState);
        var span=Assert.Single(capture.Spans,x=>x.OperationName=="postgresql.transaction.commit");
        Assert.Equal(ActivityStatusCode.Error,span.Status);Assert.Equal("failed",span.GetTagItem("ifm.postgres.outcome"));
    }
    [Fact]
    public async Task Explicit_and_implicit_rollback_are_observed_without_changing_data()
    {
        using var capture=new Capture();using var root=Capture.Root.StartActivity("rollback-test")!;
        var connection=new NpgsqlConnection(ConnectionString);await using var c=connection.TrackDisposal();await connection.OpenInstrumentedAsync();
        await Sql(connection,"CREATE TABLE rollback_probe(id integer)");
        var explicitTransaction=await connection.BeginInstrumentedTransactionAsync();
        await using(explicitTransaction.TrackDisposal()) {await Sql(connection,"INSERT INTO rollback_probe VALUES(1)",explicitTransaction);await explicitTransaction.RollbackInstrumentedAsync();}
        var implicitTransaction=await connection.BeginInstrumentedTransactionAsync();
        await using(implicitTransaction.TrackDisposal()) {await Sql(connection,"INSERT INTO rollback_probe VALUES(2)",implicitTransaction);}
        await using var check=new NpgsqlCommand("SELECT count(*) FROM rollback_probe",connection);
        Assert.Equal(0L,await check.ExecuteScalarAsync());
        Assert.Single(capture.Spans,x=>x.OperationName=="postgresql.transaction.rollback");
        Assert.Contains(capture.Spans,x=>x.OperationName=="postgresql.transaction.dispose"&&Equals(x.GetTagItem("ifm.transaction.explicit_completion_confirmed"),false));
        Assert.Equal(2,capture.Spans.Where(x=>x.OperationName=="postgresql.transaction.begin")
            .Select(x=>x.GetTagItem("ifm.transaction.id")).Distinct().Count());
    }
    [Fact]
    public async Task Cancelled_open_remains_cancelled_and_is_observed()
    {
        using var capture=new Capture();using var root=Capture.Root.StartActivity("cancel-test")!;
        var connection=new NpgsqlConnection(ConnectionString);await using var c=connection.TrackDisposal();
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>connection.OpenInstrumentedAsync(cancellation.Token));
        var span=Assert.Single(capture.Spans,x=>x.OperationName=="postgresql.connection.open");
        Assert.Equal("cancelled",span.GetTagItem("ifm.postgres.outcome"));
    }
    [Fact]
    public async Task Telemetry_observer_failure_cannot_prevent_or_invalidate_a_commit()
    {
        using var observer=new ActivityListener{ShouldListenTo=source=>source.Name==PostgresTelemetry.SourceName,
            Sample=(ref ActivityCreationOptions<ActivityContext>_)=>ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped=_=>throw new InvalidOperationException("synthetic observer failure")};
        ActivitySource.AddActivityListener(observer);
        var connection=new NpgsqlConnection(ConnectionString);await using var c=connection.TrackDisposal();await connection.OpenInstrumentedAsync();
        await Sql(connection,"CREATE TABLE observer_probe(id integer)");
        var transaction=await connection.BeginInstrumentedTransactionAsync();await using var t=transaction.TrackDisposal();
        await Sql(connection,"INSERT INTO observer_probe VALUES(1)",transaction);await transaction.CommitInstrumentedAsync();
        await using var check=new NpgsqlCommand("SELECT count(*) FROM observer_probe",connection);Assert.Equal(1L,await check.ExecuteScalarAsync());
    }
}
