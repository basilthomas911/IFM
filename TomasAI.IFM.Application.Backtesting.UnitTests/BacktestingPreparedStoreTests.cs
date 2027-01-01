using System.Collections.Immutable;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed class BacktestingPreparedStoreTests
{
 internal static BacktestingPreparedSavedConfiguration Saved(Guid? id=null,long revision=1)
 {
  var day=new DateOnly(2026,11,3);
  var strategies=BacktestingPreparedConfigurationValidation.Strategies.Select(s=>new BacktestingPreparedStrategySettings(s,true,new("America/New_York",new(9,30),new(11,0)),[])).ToImmutableArray();
  var d=new BacktestingPreparedRangeDefinition(id??Guid.NewGuid(),revision,"Fixture",day,day,"SyntheticControlled.Fixture",1,strategies,new());
  return new(d,[new(day,new string('a',64),BacktestingPreparedConfigurationValidation.Strategies)],day,["MorningBull"]);
 }
 internal static BacktestingPreparedSessionPayload Payload()=>new(1,new(2026,11,3),BacktestingPreparedSourceClassification.SyntheticControlled,new("UTC",100,200,false,new(),new(),new()),[],[],[],[],[],[],new("Controlled.InputOnly",99,[]),[],[]);
 [Fact] public async Task Wrong_database_is_rejected_before_connection_or_install()
 {
  await using var ds=NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=not_backtesting;Username=fixture;Timeout=1;Pooling=false");
  var e=Assert.Throws<InvalidOperationException>(()=>new BacktestingPreparedStore(ds));Assert.Equal("BACKTEST.SETUP.DEDICATED_CONTROL_DATABASE_REQUIRED",e.Message);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>BacktestingPreparedStoreSchema.InstallAsync(ds));
 }
 [Fact] public async Task Repository_construction_does_not_connect_or_install()
 {await using var ds=NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=ifm_backtest_control;Username=fixture;Timeout=1;Pooling=false");Assert.NotNull(new BacktestingPreparedStore(ds));}
 [Fact] public void Returning_to_an_older_profile_cannot_reset_global_selection_revision()
 {
  var current=new BacktestingPreparedStoreSelection(2,Saved());var returned=new BacktestingPreparedStoreSelection(BacktestingPreparedStore.NextSelectionVersion(current),Saved());
  Assert.Equal(3,returned.SelectionVersion);Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedStore.RequireExpected(1,returned));Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedStore.RequireExpected(2,returned));BacktestingPreparedStore.RequireExpected(3,returned);
 }
 [Fact] public void First_selection_requires_zero_token()
 {BacktestingPreparedStore.RequireExpected(0,null);Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedStore.RequireExpected(1,null));}
 [Fact] public void Counter_overflow_cannot_reset_or_commit()
 {Assert.Throws<OverflowException>(()=>BacktestingPreparedStore.NextSelectionVersion(new(long.MaxValue,Saved())));}
 [Fact] public void Only_metadata_edits_reuse_same_prepared_definition()
 {
  var saved=Saved();var metadata=saved with{Definition=saved.Definition with{Name="Renamed"},SelectedStrategies=["MorningBear"]};
  Assert.True(BacktestingPreparedStore.SamePreparedDefinition(saved,metadata));Assert.False(BacktestingPreparedStore.Same(saved,metadata));
  Assert.False(BacktestingPreparedStore.SamePreparedDefinition(saved,saved with{Definition=saved.Definition with{SourceId="Other"}}));
  Assert.False(BacktestingPreparedStore.SamePreparedDefinition(saved,saved with{Sessions=[saved.Sessions[0] with{PayloadSha256=new string('b',64)}]}));
 }
 [Fact] public void Shared_payload_encoding_and_hash_roundtrip_typed_values()
 {
  var p=Payload();var bytes=BacktestingPreparedPayloadEncoding.Encode(p);Assert.Equal(BacktestingPreparedPayloadEncoding.Sha256(p),BacktestingPreparedConfigurationValidation.PayloadSha256(p));
  Assert.Equal(bytes,BacktestingPreparedPayloadEncoding.Encode(JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes)!));
 }
}
public sealed class BacktestingPreparedStoreAccessTests
{
 [Fact] public async Task Missing_schema_reports_explicit_install_without_retry_or_automatic_install()
 {var calls=0;var e=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>BacktestingPreparedStore.AccessAsync<int>(()=>{calls++;return Task.FromException<int>(new PostgresException("Fixture","ERROR","ERROR","42P01"));},false));Assert.Equal(503,e.Status);Assert.Equal("BACKTEST.SETUP.SCHEMA_INSTALL_REQUIRED",e.Message);Assert.Equal(1,calls);}
 [Theory][InlineData(false,"BACKTEST.SETUP.STORE_READ_UNAVAILABLE")][InlineData(true,"BACKTEST.SETUP.SAVE_OUTCOME_UNKNOWN_CHECK_SAVED_SELECTION")]
 public async Task Unavailable_store_has_actionable_bounded_error_without_retry(bool write,string code)
 {var calls=0;var e=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>BacktestingPreparedStore.AccessAsync<int>(()=>{calls++;return Task.FromException<int>(new NpgsqlException("fixture transport failure"));},write));Assert.Equal(code,e.Message);Assert.Equal(1,calls);}
 [Fact] public async Task Caller_cancellation_and_optimistic_conflicts_are_not_reclassified()
 {await Assert.ThrowsAsync<OperationCanceledException>(()=>BacktestingPreparedStore.AccessAsync<int>(()=>Task.FromException<int>(new OperationCanceledException()),true));var conflict=new BacktestingControlFailure(409,"conflict");Assert.Same(conflict,await Assert.ThrowsAsync<BacktestingControlFailure>(()=>BacktestingPreparedStore.AccessAsync<int>(()=>Task.FromException<int>(conflict),true)));}
}
