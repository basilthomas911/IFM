using Ifm.SnapshotPreparationController;
using Npgsql;
public sealed class PreparationPoolDiagnosticsTests
{
 [Fact]public async Task Exact_actual_provider_identity_is_observed_without_opening_or_emitting_credentials()
 {
  await using var source=NpgsqlDataSource.Create("Host=127.0.0.1;Port=15432;Database=ifm_preparation_controlled;Username=controlled;Password=DO_NOT_EMIT_THIS;Maximum Pool Size=64;Command Timeout=120;Timeout=17;Search Path=public,reference_configuration;Application Name=ControlledPreparation");
  var actual=PreparationPoolDiagnostics.Describe(source);Assert.Equal(64,actual.MaximumPool);Assert.Equal(120,actual.CommandTimeoutSeconds);Assert.Equal(17,actual.ConnectionTimeoutSeconds);Assert.Equal("public,reference_configuration",actual.SearchPath);Assert.Equal("ControlledPreparation",actual.ApplicationName);
  Assert.DoesNotContain("DO_NOT_EMIT_THIS",System.Text.Json.JsonSerializer.Serialize(actual));Assert.DoesNotContain("Password",System.Text.Json.JsonSerializer.Serialize(actual));
 }
 [Fact]public void Existing_cache_observation_never_claims_unavailable_identity_ready()
 {var actual=PreparationPoolDiagnostics.Capture("ControlledNoOpen");Assert.Equal("ControlledNoOpen",actual.Phase);Assert.InRange(actual.Pools.Length,0,128);if(actual.Unavailable is null)Assert.Equal(actual.Pools.Length,actual.ConstructedPools);}
}
