using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed class PrivateResidentLoadFactAttribute:FactAttribute
{public PrivateResidentLoadFactAttribute(){if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_BS03_PRIVATE_POSTGRES")))Skip="Root-owned read-only PostgreSQL clone is not admitted.";}}
public sealed partial class BacktestingResidentStorageTests
{
 [PrivateResidentLoadFact] public async Task Actual_readonly_store_loads_at_host_startup_and_reuses_resident_inputs_after_restart()
 {
  var connection=Environment.GetEnvironmentVariable("IFM_BS03_PRIVATE_POSTGRES")!;var parsed=new NpgsqlConnectionStringBuilder(connection);
  Assert.Equal("127.0.0.1",parsed.Host);Assert.Equal(17433,parsed.Port);Assert.Equal("ifm_backtest_control",parsed.Database);
  Assert.Equal(@"D:\IFM\Backtesting\BS03-ResidentLoad-v1\postgres-fixture-v1",Environment.GetEnvironmentVariable("IFM_BS03_PRIVATE_FIXTURE_ROOT"));
  BacktestingPreparedResidentContext? first=null;
  for(var restart=0;restart<2;restart++)
  {
   var services=new ServiceCollection();var setup=BacktestingResidentHost.ConfigureServices(services,Options(),_=>connection);
   var descriptor=Assert.Single(services,x=>x.ServiceType==typeof(IBacktestingPreparedStore));services.Remove(descriptor);
   CountingStore? counter=null;services.AddSingleton<IBacktestingPreparedStore>(p=>counter=new CountingStore((IBacktestingPreparedStore)descriptor.ImplementationFactory!(p)));
   var preparer=new ForbiddenPreparer();services.AddSingleton<IBacktestingPreparedInputPreparer>(preparer);
   await using var provider=services.BuildServiceProvider();await BacktestingResidentHost.LoadPreparedAsync(provider,setup,default);
   var loader=provider.GetRequiredService<BacktestingPreparedResidentLoader>();var loaded=loader.Current;Assert.NotNull(loaded);
   Assert.Equal(Guid.Parse("de608a6f-692b-43cb-a868-dd5cff24a800"),loaded!.ProfileId);Assert.Equal(new DateOnly(2026,11,4),loaded.SessionDate);
   Assert.Equal("63ec767ef665ab31dd496167c45695fe39c452b9a640524a0a4f0782f1049a33",loaded.PayloadSha256);Assert.Equal(475229,loaded.InputBytes);Assert.Equal(13,loaded.Payload.ReplayRecords.Length);Assert.Equal(3,loaded.Payload.InitialSeed.PrefixLastOrdinal);
   Assert.InRange(counter!.SelectedReads,1,2);Assert.Equal(1,counter.PayloadReads);Assert.Equal(0,counter.Writes);Assert.Equal(0,counter.Lists);Assert.Equal(0,preparer.Calls);
   var reads=counter.SelectedReads;await BacktestingResidentHost.LoadPreparedAsync(provider,setup,default);Assert.Same(loaded,loader.Current);Assert.Equal(reads,counter.SelectedReads);Assert.Equal(1,counter.PayloadReads);
   loader.SelectResidentStrategies(["MorningBear"]);Assert.Same(loaded,loader.Current);Assert.Equal(reads,counter.SelectedReads);Assert.Equal(1,counter.PayloadReads);Assert.Equal(0,counter.Writes);Assert.Equal(0,preparer.Calls);
   var session=provider.GetRequiredService<BacktestingResidentSession>();Assert.False(session.Status().CanStart);Assert.Equal("BACKTEST.RESIDENT.RUNNER_NOT_BOUND",session.Status().UnavailableReason);
   if(first is null)first=loaded;else{Assert.NotEqual(first.PreparedSessionId,loaded.PreparedSessionId);Assert.Equal(first.PayloadSha256,loaded.PayloadSha256);Assert.Equal(first.InputBytes,loaded.InputBytes);}
  }
 }
}
