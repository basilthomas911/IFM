using System.Diagnostics;using Npgsql;using TomasAI.IFM.Application.Backtesting.CaseAccess;using TomasAI.IFM.Framework.Storage.Postgres;
public sealed class ResolvedConfigurationTests
{
 [Fact] public async Task Actual_final_DSN_is_checked_before_sync_and_async_Open_with_or_without_telemetry()
 {
  NormalEffectAccess.RequirePostgresConfiguration("default-no-installed-observer");var observed=0;
  NormalEffectAccess.InstallPostgresConfigurationObserver(actual=>{var resolved=new NpgsqlConnectionStringBuilder(actual);Assert.Equal(62,resolved.MaxPoolSize);Assert.Equal(120,resolved.CommandTimeout);observed++;throw new CaseAccessException("FIXTURE.RESOLVED_POOL_DENIED");});
  foreach(var telemetry in new[]{false,true})
  {
   using var listener=telemetry?new ActivityListener{ShouldListenTo=s=>s.Name==PostgresTelemetry.SourceName,Sample=(ref ActivityCreationOptions<ActivityContext> _)=>ActivitySamplingResult.AllData}:null;if(listener is not null)ActivitySource.AddActivityListener(listener);
   await using var asyncConnection=new NpgsqlConnection("Host=127.0.0.1;Port=17499;Username=fixture;Password=fixture;Database=fixture;Maximum Pool Size=62;Command Timeout=120");
   Assert.Equal("FIXTURE.RESOLVED_POOL_DENIED",(await Assert.ThrowsAsync<CaseAccessException>(()=>asyncConnection.OpenInstrumentedAsync())).Code);Assert.Equal(System.Data.ConnectionState.Closed,asyncConnection.State);
   using var syncConnection=new NpgsqlConnection(asyncConnection.ConnectionString);Assert.Equal("FIXTURE.RESOLVED_POOL_DENIED",Assert.Throws<CaseAccessException>(()=>syncConnection.OpenInstrumented()).Code);Assert.Equal(System.Data.ConnectionState.Closed,syncConnection.State);
  }
  Assert.Equal(4,observed);
 }
}
