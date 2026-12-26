using Npgsql;
using System.Text.Json;
[CollectionDefinition("Scoped credentials",DisableParallelization=true)]public sealed class ScopeCollection{}
[Collection("Scoped credentials")]public sealed class CredentialTests
{
 [Fact]public void Actual_scoped_binding_removes_inline_credentials_and_restores_exact_prior_environment()
 {
  var names=new[]{"DOTNET_ENVIRONMENT","ASPNETCORE_ENVIRONMENT","POSTGRES_BACKTEST_KEY"};var before=names.ToDictionary(n=>n,Environment.GetEnvironmentVariable);
  using(var lease=new RawTickCredentialLease("Host=127.0.0.1;Port=15432;Database=owned;Username=owned_role;Password=not-output")){
   var settings=new NpgsqlConnectionStringBuilder(lease.CredentialFreeConnectionString);Assert.True(string.IsNullOrEmpty(settings.Username));Assert.True(string.IsNullOrEmpty(settings.Password));Assert.Equal("owned",settings.Database);
   Assert.Equal("Backtesting",Environment.GetEnvironmentVariable(names[0]));Assert.Equal("Backtesting",Environment.GetEnvironmentVariable(names[1]));using var json=JsonDocument.Parse(Environment.GetEnvironmentVariable(names[2])!);Assert.Equal("owned_role",json.RootElement.GetProperty("userid").GetString());
  }
  Assert.All(names,n=>Assert.Equal(before[n],Environment.GetEnvironmentVariable(n)));
 }
 [Fact]public void Foreign_connection_fails_before_changing_process_selector(){var before=Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");Assert.Throws<InvalidDataException>(()=>new RawTickCredentialLease("Host=remote;Port=15432;Database=owned;Username=role;Password=secret"));Assert.Equal(before,Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));}
}
