using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed partial class BacktestingPreparedEditorTests
{
 [Fact] public async Task Fresh_store_uses_installed_definition_metadata_without_opening_source()
 {
  var (config,payload)=Fixture();await using var resident=new BacktestingResidentSession(TimeProvider.System);var store=new Store();
  var catalog=new BacktestingPreparedTrustedFileCatalog([new("current","Z:/does-not-exist/prepared.json",1,new('a',64),config.Definition,[payload.SessionDate])]);
  var editor=await new BacktestingPreparedConfigurationCoordinator(store,resident,[catalog]).EditorAsync(default);Assert.True(editor.CanCreate);Assert.Equal(config.Definition,editor.DefaultDefinition);Assert.Equal(payload.SessionDate,Assert.Single(Assert.Single(editor.TrustedInputs).CoveredDates));Assert.Null(editor.Selected);Assert.Equal(0,store.Writes);
  Directory.CreateDirectory(@"D:/IFM/Backtesting/BS06-CaseEditor-v1/contract-fixtures");await File.WriteAllBytesAsync(@"D:/IFM/Backtesting/BS06-CaseEditor-v1/contract-fixtures/fresh-store-editor-contract-v1.json",JsonSerializer.SerializeToUtf8Bytes(editor,BacktestingPreparedConfigurationValidation.Json));
  var missing=new BacktestingPreparedTrustedFileCatalog([new("no-metadata","Z:/does-not-exist/prepared.json",1,new('a',64))]);var unavailable=await new BacktestingPreparedConfigurationCoordinator(store,resident,[missing]).EditorAsync(default);Assert.False(unavailable.CanCreate);Assert.Equal("BACKTEST.PREPARED.INSTALLED_DEFAULT_DEFINITION_REQUIRED",unavailable.UnavailableReason);
 }
 [Fact] public async Task Explicit_new_profile_upgrades_old_inputs_without_changing_old_bundle()
 {
  var (current,payload)=Fixture();var oldRoot=@"D:\IFM\Backtesting\BS02-PreparedStore-v1\qualified-input-import-v1\output-v3";
  var oldPayload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(Path.Combine(oldRoot,"prepared-session.json")))!;
  var oldConfig=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(Path.Combine(oldRoot,"configuration.json")))!;
  var store=new Store();await using var resident=new BacktestingResidentSession(TimeProvider.System);
  store.Seed(oldConfig,oldPayload);var oldHash=oldConfig.Sessions.Single().PayloadSha256;var replacement=new BacktestingPreparedTrustedInputCatalog(new Dictionary<string,ImmutableArray<BacktestingPreparedSessionPayload>>{{"current",[payload]}});var coordinator=new BacktestingPreparedConfigurationCoordinator(store,resident,[replacement]);
  var failure=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>coordinator.ApplyAsync(new(Guid.NewGuid(),1,oldConfig.Definition,oldPayload.SessionDate,["MorningBull"],"current"),true,default));Assert.Equal("BACKTEST.PREPARED.USE_NEW_PROFILE_FOR_INPUT_UPGRADE",failure.Message);Assert.Equal(oldConfig.Definition.ProfileId,store.Current!.Configuration.Definition.ProfileId);
  var definition=current.Definition with{ProfileId=Guid.NewGuid(),Revision=1};var created=await coordinator.ApplyAsync(new(Guid.NewGuid(),1,definition,payload.SessionDate,["MorningBull"],"current"),true,default);Assert.Equal("Prepared",created.Action);Assert.Equal(1,created.PreparedSessions);
  var before=await store.LoadSessionAsync(oldConfig.Definition.ProfileId,oldConfig.Definition.Revision,oldPayload.SessionDate);Assert.Same(oldPayload,before);Assert.True(before.FeedPublications.IsDefault);var after=await store.LoadSessionAsync(definition.ProfileId,1,payload.SessionDate);
  var factory=new BacktestingPreparedWorkflowRunnerFactory();Assert.Throws<BacktestingControlFailure>(()=>factory.Create(new(Guid.NewGuid(),oldConfig.Definition.ProfileId,1,oldPayload.SessionDate,oldHash,before,1,oldConfig.Definition)));
  Assert.NotNull(factory.Create(new(Guid.NewGuid(),definition.ProfileId,1,payload.SessionDate,created.Selection.Configuration.Sessions.Single().PayloadSha256,after,1,definition)));Assert.Equal(2,(await store.ListAsync()).Count);
 }
}
