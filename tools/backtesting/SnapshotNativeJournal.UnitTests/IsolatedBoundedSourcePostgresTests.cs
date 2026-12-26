using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class OwnedBoundedJournalFactAttribute:FactAttribute
{
 public OwnedBoundedJournalFactAttribute(){if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_SP12_BOUNDED_PG_CONNECTION")))Skip="Requires explicitly owned nonfinancial private PostgreSQL fixture.";}
}
[CollectionDefinition("Owned bounded original journal",DisableParallelization=true)]public sealed class OwnedBoundedJournalCollection{}
/// <summary>Opt-in component probe only. No actors, strategy, native process, broker or financial tables are invoked.</summary>
[Collection("Owned bounded original journal")]
public sealed class IsolatedBoundedSourcePostgresTests
{
 [OwnedBoundedJournalFact]public async Task Actual_original_append_sql_payload_caps_and_bounded_codec()
 {
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));var token=deadline.Token;
  var raw=Environment.GetEnvironmentVariable("IFM_SP12_BOUNDED_PG_CONNECTION")!;var connection=new NpgsqlConnectionStringBuilder(raw);
  var role=Environment.GetEnvironmentVariable("IFM_SP12_BOUNDED_PG_ROLE");var marker=Environment.GetEnvironmentVariable("IFM_SP12_BOUNDED_PG_MARKER");
  if(connection.Host!="127.0.0.1"||connection.Port!=15432||!System.Text.RegularExpressions.Regex.IsMatch(connection.Database??"","^ifm_(backtest|sp12_source)_[a-z0-9_]{8,100}$")||string.IsNullOrWhiteSpace(role)||string.IsNullOrWhiteSpace(marker)||connection.Username!=role)throw new InvalidDataException("Explicit owned private source fixture required.");
  await using(var guard=new NpgsqlConnection(raw)){
   await guard.OpenAsync(token);await using var command=new NpgsqlCommand("SELECT current_user,shobj_description(oid,'pg_database') FROM pg_database WHERE datname=current_database()",guard);await using var result=await command.ExecuteReaderAsync(token);Assert.True(await result.ReadAsync(token));Assert.Equal(role,result.GetString(0));Assert.False(result.IsDBNull(1));Assert.Equal(marker,result.GetString(1));
  }
  using var credential=new CredentialLease(connection);connection.Remove("Username");connection.Remove("Password");
  var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,connection.ConnectionString,"System.Data.Postgres");
  await new EventSourceSchemaDb(settings,NullLogger<DbProvider>.Instance).CreateAllAsync();
  var repositories=new Dictionary<Type,object>();var databases=new DbContextFactory(new DbContextResolver(type=>repositories[type]));
  await using var source=new EventSourceActorDbContext(settings,databases,NullLogger<DbProvider>.Instance);repositories.Add(typeof(IObjectRepository<EventSourceActorDbContext>),source);
  var session=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","SyntheticControlled.BoundedSource");var epoch=Guid.NewGuid();
  // The large non-frame state is deliberately retained in the original stream but must never enter the frame reader.
  var state=new EsDailySessionStateSnapshottedEvent{Id=Guid.NewGuid(),EntityId=session,Subject=new(ActorType.Event,EsDailySessionStateSnapshottedEvent.Actor,EsDailySessionStateSnapshottedEvent.Verb,session.Format()),AggregateId=new string('s',200000)};
  EsDailyFramesObservedEvent Frame(long ordinal)=>new(){Id=Guid.NewGuid(),EntityId=session,SourceEpoch=epoch,PreviousOrdinal=ordinal-1,PreviousNs=(ordinal-1)*100,Subject=new(ActorType.Event,EsDailyFramesObservedEvent.Actor,EsDailyFramesObservedEvent.Verb,session.Format()),Frames=[new(ordinal,ordinal*100,6000,1,false,1,false,0)]};
  var first=Frame(1);var second=Frame(2);
  await source.SaveEventsAsync(session.CommandStream,Guid.NewGuid(),new DomainEventCollection([state,first,second]),0,token);
  var limits=new EsDailyJournalReadLimits(2048,64,4,8192,1048576,2097152,8388608,67108864,32,100000);
  var reader=new EsDailyBoundedOriginalJournalReader(databases,limits);Assert.Equal(3,await reader.HeadAsync(session.CommandStream,token));var page=await reader.ReadAsync(session.CommandStream,0,3,token);Assert.Equal(3,page.Head);Assert.Equal(3,page.Rows.Count);Assert.Null(page.Rows[0].Payload);Assert.False(page.Rows[0].IsFrames);Assert.Equal(0,page.Rows[0].OriginalEncodedBytes);
  Assert.Equal(first.Id,EsDailyBoundedFrameEvent.Decode(page.Rows[1],limits,2048).Id);Assert.Equal(second.Id,EsDailyBoundedFrameEvent.Decode(page.Rows[2],limits,2047).Id);
  var pageBytes=checked((int)Math.Max(page.Rows[1].OriginalEncodedBytes,page.Rows[2].OriginalEncodedBytes));var pageLimited=new EsDailyBoundedOriginalJournalReader(databases,limits with{MaximumEventBytes=pageBytes,MaximumPagePayloadBytes=pageBytes});var capped=await pageLimited.ReadAsync(session.CommandStream,0,3,token);Assert.NotNull(capped.Rows[1].Payload);Assert.Null(capped.Rows[2].Payload);Assert.True(capped.Rows[2].Rejected);
  var eventLimited=new EsDailyBoundedOriginalJournalReader(databases,limits with{MaximumEventBytes=1});var rejected=await eventLimited.ReadAsync(session.CommandStream,0,3,token);Assert.All(rejected.Rows.Skip(1),row=>{Assert.Null(row.Payload);Assert.True(row.Rejected);});
  using var cursor=new EsDailyBoundedExitFrameCursor(reader,session,epoch);Assert.Equal(2,(await cursor.ReadAsync(token)).Count);
 }
 sealed class CredentialLease:IDisposable
 {
  readonly Dictionary<string,string?> previous=[];
  public CredentialLease(NpgsqlConnectionStringBuilder value){try{Set("DOTNET_ENVIRONMENT","Test");Set("ASPNETCORE_ENVIRONMENT","Test");Set("POSTGRES_TEST_KEY",JsonSerializer.Serialize(new{userid=value.Username,password=value.Password}));}catch{Dispose();throw;}}
  void Set(string name,string value){previous.Add(name,Environment.GetEnvironmentVariable(name));Environment.SetEnvironmentVariable(name,value);}
  public void Dispose(){foreach(var entry in previous)Environment.SetEnvironmentVariable(entry.Key,entry.Value);previous.Clear();}
 }
}
