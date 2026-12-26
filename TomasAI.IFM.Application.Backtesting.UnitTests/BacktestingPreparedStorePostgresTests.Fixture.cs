using System.Collections.Immutable;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class PrivatePreparedPostgresFactAttribute:FactAttribute
{public PrivatePreparedPostgresFactAttribute(){if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_BS02_PRIVATE_POSTGRES")))Skip="Root-owned disposable PostgreSQL fixture is not admitted.";}}
public sealed partial class BacktestingPreparedStorePostgresTests
{
 static readonly Guid ProfileA=Guid.Parse("b5020000-0000-0000-0000-000000000001");
 static readonly Guid ProfileB=Guid.Parse("b5020000-0000-0000-0000-000000000002");
 static readonly DateOnly Day=new(2026,11,3);
 static NpgsqlDataSource Source()
 {
  var connection=Environment.GetEnvironmentVariable("IFM_BS02_PRIVATE_POSTGRES")??throw new InvalidOperationException("Private fixture is required.");var p=new NpgsqlConnectionStringBuilder(connection);
  if(p.Host!="127.0.0.1"||p.Port!=17432||p.Database!="ifm_backtest_control"||Environment.GetEnvironmentVariable("IFM_BS02_PRIVATE_FIXTURE_ROOT")!=@"D:\IFM\Backtesting\BS02-PreparedStore-v1\postgres-fixture-v1")throw new InvalidOperationException("Disposable fixture identity is not admitted.");return NpgsqlDataSource.Create(connection);
 }
 static BacktestingPreparedRangeDefinition Definition(Guid id)=>BacktestingPreparedStoreTests.Saved(id).Definition with{EndDateInclusive=Day.AddDays(1)};
 static EsDailyNumber Number(string n,string unit)=>new(EsDailyNumericType.Decimal,unit,"ControlledPersistenceFixture",n);
 static BacktestingPreparedSessionPayload Payload(BacktestingPreparedRangeDefinition d,DateOnly day)
 {
  var open=BacktestingPreparedConfigurationValidation.WindowNs(day,new(9,30),"America/New_York");
  var p=new BacktestingPreparedProvenance(d.SourceId,new string('a',64),"Fixture.v1",true,"ExplicitControlledFixture");
  return new(1,day,BacktestingPreparedSourceClassification.SyntheticControlled,new("America/New_York",open,open+3600000000000,false,new(),new(),new()),[new("ES","ES20261218",1,Number("0.25","points"),Number("50","USD/point"))],[],[],[],d.Strategies.Select(s=>new BacktestingPreparedStrategyBinding(s.Strategy,BacktestingPreparedConfigurationValidation.WindowNs(day,s.Window.StartInclusive,s.Window.TimeZone),BacktestingPreparedConfigurationValidation.WindowNs(day,s.Window.EndExclusive,s.Window.TimeZone),[])).ToImmutableArray(),[new(1,190523,open,open+1,open+1,1,BacktestingPreparedReplayKind.Trade,Number("6000","points"),1,[],[],p,42)],new("EmptyControlledDetector",open,[]),[],d.Strategies.Select(s=>new BacktestingPreparedStrategyTemplate(s.Strategy,new(),new(),new(),new(),new(),p)).ToImmutableArray());
 }
 [Fact] public void Controlled_persistence_fixture_matches_typed_contract(){var d=Definition(ProfileA);BacktestingPreparedConfigurationValidation.Definition(d);BacktestingPreparedConfigurationValidation.Payload(Payload(d,Day),d);BacktestingPreparedConfigurationValidation.Payload(Payload(d,Day.AddDays(1)),d);}
 static BacktestingPreparedSessionReference Reference(BacktestingPreparedSessionPayload p)=>new(p.SessionDate,BacktestingPreparedPayloadEncoding.Sha256(p),BacktestingPreparedConfigurationValidation.Strategies);
 static async Task<long> Count(NpgsqlDataSource ds,string table)
 {if(table is not("backtesting_configuration" or "backtesting_prepared_data"))throw new ArgumentException(nameof(table));await using var q=ds.CreateCommand("SELECT COUNT(*) FROM backtesting_setup."+table);return Convert.ToInt64(await q.ExecuteScalarAsync());}
 static async Task VerifyCounts(NpgsqlDataSource ds,long configs,long payloads)
 {Assert.Equal(configs,await Count(ds,"backtesting_configuration"));Assert.Equal(payloads,await Count(ds,"backtesting_prepared_data"));}
}
