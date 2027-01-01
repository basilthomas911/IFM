using System.Collections.Immutable;
using System.Security.Cryptography;
using IFM.Qualification.EsDailyLiveSource;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using Xunit;
public sealed class LivePreparationBindingsTests:IDisposable
{
 readonly string folder=Path.Combine(Path.GetTempPath(),"IFM.IN04.Bindings."+Guid.NewGuid().ToString("N"));
 readonly string environment="IN04_BINDING_UNIT_"+Guid.NewGuid().ToString("N");
 public LivePreparationBindingsTests(){Directory.CreateDirectory(folder);Environment.SetEnvironmentVariable(environment,"Host=127.0.0.1;Database=UnitOnly");}
 IConfiguration Configuration(bool map=true,string? database="QualifiedCopy")
 {
  var values=new Dictionary<string,string?>{{LiveReadOnlyPreparationSources.ConnectionEnvironmentKey,environment}};
  if(map)foreach(var name in LivePreparationBindings.ConnectionNames){values[$"IN04:SourceConnections:{name}:Database"]=database;values[$"IN04:SourceConnections:{name}:ExpectedDatabaseOid"]="42";}
  return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
 }
 [Fact]public void Legacy_single_source_remains_explicit_environment_only(){var b=LivePreparationBindings.ReadSources(Configuration(false));foreach(var name in LivePreparationBindings.ConnectionNames)Assert.Equal("UnitOnly",new NpgsqlConnectionStringBuilder(b.Settings[name].ConnectionString).Database);}
 [Fact]public void All_five_contexts_use_explicit_databases_and_keep_read_only_enforcement(){var b=LivePreparationBindings.ReadSources(Configuration());var read=LiveReadOnlyPreparationSources.ReadOnlySettings(b.Settings);foreach(var name in LivePreparationBindings.ConnectionNames){var value=new NpgsqlConnectionStringBuilder(read[name].ConnectionString);Assert.Equal("QualifiedCopy",value.Database);Assert.Equal("-c default_transaction_read_only=on",value.Options);Assert.Equal((uint)42,b.Expectations.Connections[name].DatabaseOid);}}
 [Fact]public void Partial_context_map_is_rejected(){var c=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{LiveReadOnlyPreparationSources.ConnectionEnvironmentKey,environment},{"IN04:SourceConnections:MarketDataDbConnection:Database","QualifiedCopy"}}).Build();Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadSources(c));}
 [Fact]public void Unknown_context_map_is_rejected(){var c=(IConfigurationRoot)Configuration();c["IN04:SourceConnections:Unexpected:Database"]="Unknown";Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadSources(c));}
 [Fact]public void Missing_database_in_explicit_map_is_rejected()=>Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadSources(Configuration(database:"")));
 [Fact]public void Invalid_expected_database_oid_is_rejected(){var c=(IConfigurationRoot)Configuration();c["IN04:SourceConnections:ConfigurationDbConnection:ExpectedDatabaseOid"]="0";Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadSources(c));}
 [Fact]public void Misspelled_source_property_is_rejected(){var c=(IConfigurationRoot)Configuration();c["IN04:SourceConnections:ConfigurationDbConnection:ExpectedOid"]="42";Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadSources(c));}
 [Fact]public void Read_only_override_in_base_source_is_rejected(){Environment.SetEnvironmentVariable(environment,"Host=127.0.0.1;Database=UnitOnly;Options=-c default_transaction_read_only=off");var source=LivePreparationBindings.ReadSources(Configuration());Assert.Throws<InvalidDataException>(()=>LiveReadOnlyPreparationSources.ReadOnlySettings(source.Settings));}
 IConfiguration CalendarConfiguration()
 {
  var path=Path.Combine(folder,"calendar.json");File.WriteAllText(path,"{\"Version\":1,\"TimeZone\":\"America/New_York\",\"InputScope\":\"Unit December 2026\",\"Holidays\":[\"2026-12-25\"],\"EarlyCloses\":[{\"Date\":\"2026-12-24\",\"LocalClose\":\"13:15\"}]}");
  return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"IN04:ExchangeCalendar:Path",path},{"IN04:ExchangeCalendar:Sha256",Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))}}).Build();
 }
 [Fact]public void Pinned_holiday_and_early_close_are_restored_without_defaults(){var binding=LivePreparationBindings.ReadCalendar(CalendarConfiguration());var restored=EsDailyBinaryAuditCodec.Decode<LiveExchangeCalendarInput>(EsDailyBinaryAuditCodec.Encode(binding.Input));var calendar=restored.Create();Assert.False(calendar.IsTradingDate(new(2026,12,25)));Assert.Equal(new DateTimeOffset(2026,12,24,18,15,0,TimeSpan.Zero),calendar.GetSession(new(2026,12,24)).EndUtc);Assert.True(calendar.IsTradingDate(new(2026,12,31)));}
 [Fact]public void Calendar_pin_change_is_rejected(){var c=CalendarConfiguration();File.AppendAllText(c["IN04:ExchangeCalendar:Path"]!," ");Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadCalendar(c));}
 [Fact]public void Missing_calendar_is_rejected()=>Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadCalendar(Configuration(false)));
 [Fact]public void Malformed_pinned_calendar_is_rejected(){var c=(IConfigurationRoot)CalendarConfiguration();var path=c["IN04:ExchangeCalendar:Path"]!;File.WriteAllText(path,"{}");c["IN04:ExchangeCalendar:Sha256"]=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));Assert.Throws<InvalidDataException>(()=>LivePreparationBindings.ReadCalendar(c));}
 [Fact]public void Duplicate_or_conflicting_calendar_dates_are_rejected(){var d=new DateOnly(2026,12,25);var input=new LiveExchangeCalendarInput(1,"America/New_York",[d,d],[],"Unit");Assert.Throws<InvalidDataException>(()=>input.Create());Assert.Throws<InvalidDataException>(()=>(input with{Holidays=[d],EarlyCloses=[new(d,new(13,15))]}).Create());}
 [Fact]public void Read_only_receipt_retains_database_identity_in_binary(){var proof=new LiveReadOnlySessionStatus("ConfigurationDbConnection","on","on"){Database="QualifiedCopy",DatabaseOid=42};Assert.Equal(proof,EsDailyBinaryAuditCodec.Decode<LiveReadOnlySessionStatus>(EsDailyBinaryAuditCodec.Encode(proof)));}
 public void Dispose(){Environment.SetEnvironmentVariable(environment,null);Directory.Delete(folder,true);}
}
