using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedStorePostgresTests
{
 [PrivatePreparedPostgresFact] public async Task Qualified_thirteen_row_import_saves_and_reopens_without_preparation()
 {
  var directory=Environment.GetEnvironmentVariable("IFM_BS02_PRIVATE_IMPORT_DIRECTORY")??throw new InvalidOperationException("Frozen typed import directory required.");
  var expected=Environment.GetEnvironmentVariable("IFM_BS02_PRIVATE_IMPORT_PAYLOAD_SHA256")??throw new InvalidOperationException("Frozen typed payload SHA required.");
  var full=Path.GetFullPath(directory);if(!full.StartsWith(@"D:\IFM\Backtesting\BS02-PreparedStore-v1\qualified-input-import-",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Only the root-qualified typed import is admitted.");
  var configPath=Path.Combine(full,"configuration.json");var payloadPath=Path.Combine(full,"prepared-session.json");
  Assert.InRange(new FileInfo(configPath).Length,1,1048576);Assert.InRange(new FileInfo(payloadPath).Length,1,67108864);
  var config=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(await File.ReadAllBytesAsync(configPath))!;
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(await File.ReadAllBytesAsync(payloadPath))!;
  Assert.Equal(expected,Assert.Single(config.Sessions).PayloadSha256);Assert.Equal(expected,BacktestingPreparedPayloadEncoding.Sha256(payload));
  Assert.Equal(13,payload.ReplayRecords.Length);Assert.Equal(4,payload.StrategyTemplates.Length);Assert.Equal(BacktestingPreparedSourceClassification.SyntheticControlled,payload.Classification);
  await using(var ds=Source())
  {
   var store=new BacktestingPreparedStore(ds);var prior=await store.LoadSelectedAsync();Assert.NotNull(prior);Assert.Equal(ProfileA,prior!.Configuration.Definition.ProfileId);
   var saved=await store.SaveCompletedAsync(prior.SelectionVersion,config,[payload]);Assert.Equal(prior.SelectionVersion+1,saved.SelectionVersion);await VerifyCounts(ds,4,4);
  }
  // New data source/repository: loading only. No installer, preparer, source files or archives are used here.
  await using(var reopenedSource=Source())
  {
   var reopened=new BacktestingPreparedStore(reopenedSource);var selected=await reopened.LoadSelectedAsync();Assert.NotNull(selected);
   Assert.Equal(config.Definition.ProfileId,selected!.Configuration.Definition.ProfileId);Assert.True(BacktestingPreparedStore.Same(config,selected.Configuration));
   var loaded=await reopened.LoadSessionAsync(config.Definition.ProfileId,config.Definition.Revision,config.SelectedSessionDate);
   Assert.Equal(BacktestingPreparedPayloadEncoding.Encode(payload),BacktestingPreparedPayloadEncoding.Encode(loaded));await VerifyCounts(reopenedSource,4,4);
  }
 }
}
