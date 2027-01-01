using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed partial class BacktestingPreparedEditorTests
{
 [Fact] public async Task Catalog_impact_metadata_and_covered_selection_never_prepare_or_change_draft()
 {
  var (config,payload)=Fixture();var store=new Store();await using var resident=new BacktestingResidentSession(TimeProvider.System);
  var preparer=new CountingPreparer(payload);var coordinator=new BacktestingPreparedConfigurationCoordinator(store,resident,[preparer]);
  await coordinator.ApplyAsync(new(Guid.NewGuid(),0,config.Definition,payload.SessionDate,["MorningBull"],"fixture"),true,default);
  var editor=await coordinator.EditorAsync(default);Assert.Equal(4,editor.Fields.Count(x=>x.Name=="Strategies.Enabled"));Assert.Equal(4,editor.Fields.Count(x=>x.Name=="Strategies.Window.StartInclusive"));Assert.All(editor.Fields.Where(x=>x.Name is "Strategies.Parameters" or "FaultInputs" or "Strategies.Window.TimeZone"),x=>Assert.False(x.Editable));Assert.Equal(config.Definition.SourceId,Assert.Single(editor.TrustedInputs).SourceId);
  Directory.CreateDirectory(@"D:/IFM/Backtesting/BS06-CaseEditor-v1/contract-fixtures");await File.WriteAllBytesAsync(@"D:/IFM/Backtesting/BS06-CaseEditor-v1/contract-fixtures/editor-contract-v1.json",System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(editor,BacktestingPreparedConfigurationValidation.Json));
  var noOp=await coordinator.ImpactAsync(new(Guid.NewGuid(),1,config.Definition,payload.SessionDate,[]),default);Assert.Equal("NoOp",noOp.Action);Assert.True(noOp.CanApply);
  var writes=store.Writes;var draft=new BacktestingPreparedDraft(Guid.NewGuid(),1,config.Definition with{Name="draft rename"},payload.SessionDate,["MorningBear"]);
  var impact=await coordinator.ImpactAsync(draft,default);Assert.Equal("MetadataOnly",impact.Action);Assert.False(impact.RequiresPreparation);Assert.Equal(1,impact.ProposedRevision);Assert.Equal(writes,store.Writes);Assert.Equal(config.Definition.Name,store.Current!.Configuration.Definition.Name);
  var renamed=await coordinator.ApplyAsync(draft,false,default);Assert.Equal(1,preparer.Calls);Assert.Equal(config.Sessions[0].PayloadSha256,renamed.Selection.Configuration.Sessions[0].PayloadSha256);
  await coordinator.SelectAsync(2,config.Definition.ProfileId,config.Definition.Revision,payload.SessionDate,["AfternoonBullFade","AfternoonBearExtension"],default);Assert.Equal(1,preparer.Calls);
 }
 [Fact] public async Task Result_quota_reuses_inputs_and_unsupported_edits_preserve_selection()
 {
  var (config,payload)=Fixture();var store=new Store();await using var resident=new BacktestingResidentSession(TimeProvider.System);var preparer=new CountingPreparer(payload);var coordinator=new BacktestingPreparedConfigurationCoordinator(store,resident,[preparer]);
  await coordinator.ApplyAsync(new(Guid.NewGuid(),0,config.Definition,payload.SessionDate,["MorningBull"],"fixture"),true,default);
  var next=config.Definition with{Revision=2,Limits=config.Definition.Limits with{MaximumResultBytes=1024}};
  var result=await coordinator.ApplyAsync(new(Guid.NewGuid(),1,next,payload.SessionDate,["MorningBull"]),false,default);Assert.Equal("BindingsOnly",result.Action);Assert.Equal(0,store.PayloadReads);Assert.Equal(1,preparer.Calls);Assert.Equal(config.Sessions[0].PayloadSha256,result.Selection.Configuration.Sessions[0].PayloadSha256);
  var bad=next with{Revision=3,Strategies=next.Strategies.SetItem(0,next.Strategies[0] with{Window=next.Strategies[0].Window with{TimeZone="UTC"}})};
  var impact=await coordinator.ImpactAsync(new(Guid.NewGuid(),2,bad,payload.SessionDate,["MorningBull"]),default);Assert.False(impact.CanApply);Assert.Contains("TIMEZONE_EDIT_NOT_BOUND",impact.Reason);
  await Assert.ThrowsAsync<BacktestingControlFailure>(()=>coordinator.ApplyAsync(new(Guid.NewGuid(),2,bad,payload.SessionDate,["MorningBull"]),true,default));Assert.Equal(2,store.Current!.Configuration.Definition.Revision);Assert.Equal(1,preparer.Calls);
  var expanded=next with{Revision=3,Strategies=next.Strategies.SetItem(0,next.Strategies[0] with{Window=next.Strategies[0].Window with{StartInclusive=next.Strategies[0].Window.StartInclusive.AddMinutes(-1)}})};
  var failure=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>coordinator.ApplyAsync(new(Guid.NewGuid(),2,expanded,payload.SessionDate,["MorningBull"],"fixture"),true,default));Assert.Contains("WINDOW_OUTSIDE_PREPARED_COVERAGE",failure.Message);Assert.Equal(2,store.Current.Configuration.Definition.Revision);
 }
 sealed class CountingPreparer(BacktestingPreparedSessionPayload payload):IBacktestingPreparedInputPreparer,IBacktestingPreparedEditorInputCatalog
 {
  public int Calls;
  public IReadOnlyList<BacktestingPreparedEditorTrustedInput> Describe()=>[new("fixture",payload.ReplayRecords[0].Provenance.SourceId,[payload.SessionDate],true)];
  public Task<ImmutableArray<BacktestingPreparedSessionPayload>> PrepareAsync(BacktestingPreparedPreparationRequest request,CancellationToken token){Calls++;return new BacktestingPreparedTrustedInputCatalog(new Dictionary<string,ImmutableArray<BacktestingPreparedSessionPayload>>{{"fixture",[payload]}}).PrepareAsync(request,token);}
 }
}
