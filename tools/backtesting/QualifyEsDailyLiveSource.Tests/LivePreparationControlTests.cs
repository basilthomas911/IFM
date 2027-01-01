using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IFM.Qualification.EsDailyLiveSource;
using Xunit;
public sealed class LivePreparationControlTests:IDisposable
{
 readonly string folder=Path.Combine(Path.GetTempPath(),"IFM.IN04.ControlTests."+Guid.NewGuid().ToString("N"));
 string Config=>Path.Combine(folder,"profile.json");
 public LivePreparationControlTests()=>Directory.CreateDirectory(folder);
 LivePreparationControlRequest Request(string json,bool allow=true,int deadline=180000)
 {
  File.WriteAllText(Config,json,Encoding.UTF8);var sha=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Config)));
  return new(Config,sha,Path.Combine(folder,"output"),allow,deadline);
 }
 const string Good="{\"IN04\":{\"PostgresConnectionStringEnvironmentVariable\":\"EXISTING_DSN_NAME_ONLY\"}}";
 [Fact]public void Actual_reads_require_explicit_opt_in(){var q=Request(Good,false);Assert.Throws<InvalidDataException>(q.Validate);}
 [Fact]public void Pinned_config_reads_only_environment_variable_name(){var q=Request(Good);q.Validate();var c=LivePreparationControl.ReadConfiguration(q);Assert.Equal("EXISTING_DSN_NAME_ONLY",c["IN04:PostgresConnectionStringEnvironmentVariable"]);}
 [Fact]public void Changed_config_is_rejected_before_query_composition(){var q=Request(Good);File.AppendAllText(Config," ");Assert.Throws<InvalidDataException>(()=>LivePreparationControl.ReadConfiguration(q));}
 [Fact]public void Financial_activation_in_configuration_is_rejected(){var q=Request("{\"IN04\":{\"PostgresConnectionStringEnvironmentVariable\":\"name\"},\"AppSettings\":{\"EsDailySnapshot\":{\"FinancialExecutionEnabled\":true}}}");Assert.Throws<InvalidDataException>(()=>LivePreparationControl.ReadConfiguration(q));}
 [Fact]public void Development_openings_in_configuration_are_rejected(){var q=Request("{\"IN04\":{\"PostgresConnectionStringEnvironmentVariable\":\"name\"},\"AppSettings\":{\"IntrinsicTimeStrategyWorkflow\":{\"ExecuteDevelopmentOpenings\":true}}}");Assert.Throws<InvalidDataException>(()=>LivePreparationControl.ReadConfiguration(q));}
 [Fact]public void Missing_dsn_name_is_rejected(){var q=Request("{}");Assert.Throws<InvalidDataException>(()=>LivePreparationControl.ReadConfiguration(q));}
 [Theory][InlineData(0)][InlineData(300001)]public void Unbounded_capture_is_rejected(int timeout){var q=Request(Good,true,timeout);Assert.Throws<InvalidDataException>(q.Validate);}
 [Fact]public async Task Inspection_cannot_connect_without_actual_read_opt_in()
 {
  var q=Request(Good,false);var path=Path.Combine(folder,"request.json");File.WriteAllText(path,JsonSerializer.Serialize(q));
  try{await Assert.ThrowsAsync<InvalidDataException>(()=>LivePreparationControl.InspectAsync(path));Assert.False(Directory.Exists(q.OutputDirectory));}finally{File.Delete(path);}
 }
 [Fact]public async Task Capture_cannot_start_Sdk_without_actual_read_opt_in()
 {
  var q=Request(Good,false);var path=Path.Combine(folder,"request.json");File.WriteAllText(path,JsonSerializer.Serialize(q));
  try{await Assert.ThrowsAsync<InvalidDataException>(()=>LivePreparationControl.RunAsync(path));Assert.False(Directory.Exists(q.OutputDirectory));}finally{File.Delete(path);}
 }
 public void Dispose(){if(File.Exists(Config))File.Delete(Config);Directory.Delete(folder);}
}
