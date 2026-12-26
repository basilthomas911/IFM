using Npgsql;
using Ifm.SnapshotNativeRawTickStore;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
internal static class RawTickProbeOperation
{
 public static async Task<object> RunAsync(string connection,CaseResourcePlan plan,CaseResourceBackendReceipt receipt,RawTickProbeAdmission admission,Task monitor)
 {
  const long MiB=1048576;var h=plan.Bindings.RequestSha256;
  var profile=new SupervisionProfile(h,"RawTick.OwnedSql.Component.v1",120,50,30,60,30,60,30,10,64,4*MiB,4,admission.MaximumPrivateBytes,4,512*MiB,256*MiB,64*MiB,64*MiB,64,4*MiB,100,new(1,1,100,1000,1,1,100,100,100,100),100,100);
  using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),h,DateTimeOffset.UtcNow,profile).BindRun(plan.Attempt.RunId,plan.Attempt.Generation),_=>{});
  using var credentials=new RawTickCredentialLease(connection);
  var actual=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres(credentials.CredentialFreeConnectionString),defaultQueryTimeout:new(TimeSpan.FromSeconds(30)));
  var db=new SnapshotBoundPostgres(actual,owner,plan.Bindings);await db.VerifyAsync();
  var scope=new NativeTickStoreScope(plan.Attempt.RunId,plan.Attempt.Generation,receipt.PostgresDatabase,receipt.RuntimePrincipal,"GLBX.MDP3","ES20261218",new(2026,11,4),Guid.NewGuid(),10252,1);
  var at=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);
  var trade=new FuturesTickTradeDataInsertedEvent{Id=Guid.NewGuid(),EntityId=new(scope.Contract,scope.ValueDate,AssetTypeId.Futures),TickDataId=new(scope.Contract,scope.ValueDate,42,at),AssetTypeId=AssetTypeId.Futures,Dataset=scope.Dataset,SourceDataset=scope.Dataset,SourceGenerationId=scope.SourceGeneration,DefinitionDate=scope.ValueDate,PublisherId=scope.Publisher,InstrumentId=scope.Instrument,ReceivedOn=at.AddTicks(7),TradeData=new(uint.MaxValue,1793822400000000001,1793822400000000099,255,6000250000000,6000.2500m,uint.MaxValue,255,254,253)};
  var cells=new[]{new FuturesTickQuoteData(uint.MaxValue,1793822400000000001,1793822400000000099,255,long.MinValue,null,uint.MaxValue,uint.MaxValue,6000250000000,6000.2500m,uint.MaxValue,uint.MaxValue)};
  var quote=new FuturesTickQuoteDataInsertedEvent{Id=Guid.NewGuid(),EntityId=trade.EntityId,TickDataId=new(scope.Contract,scope.ValueDate,43,at),AssetTypeId=AssetTypeId.Futures,Dataset=scope.Dataset,SourceDataset=scope.Dataset,SourceGenerationId=scope.SourceGeneration,DefinitionDate=scope.ValueDate,PublisherId=scope.Publisher,InstrumentId=scope.Instrument,ReceivedOn=at,QuoteCount=1,QuoteData=new(cells,1)};
  var probe=NativeTickStoreSqlQualifier.RunAsync(db,scope,new(64,1048576,4194304,16),TimeProvider.System,trade,quote,owner.AdmissionToken);
  var first=await Task.WhenAny(probe,monitor,Task.Delay(admission.MaximumProbeMilliseconds));
  if(first!=probe){if(first==monitor)await monitor;throw new TimeoutException("RAW_TICK_PROBE.ACTUAL_SOURCE_TASK_UNJOINED");}
  var result=await probe;
  await using var observation=new NpgsqlConnection(connection);await observation.OpenAsync();
  await using var query=new NpgsqlCommand("SELECT schemaname||'.'||tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1",observation);
  await using var rows=await query.ExecuteReaderAsync();var names=new List<string>();while(await rows.ReadAsync())names.Add(rows.GetString(0));
  if(!names.SequenceEqual(new[]{"public.harness_native_quote_cells","public.harness_native_tick_events"}))throw new InvalidDataException("RAW_TICK_PROBE.FOREIGN_OR_FINANCIAL_TABLE");
  return new{SqlQualification=result,IndependentFinancialAbsence=new{Schema="IFM.SP16.FreshPrivateNoFinancialMutation.v1",ActualTables=names,FreshBeforeTableCount=0,AfterOnlyDeclaredSourceTables=true,HasFinancialTables=false,Scope="Fresh isolated database only; no claims about existing development accounts"}};
 }
}

