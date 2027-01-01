using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed partial class BacktestingPreparedEditorTests
{
 static readonly string Input=@"D:\IFM\Backtesting\BS04-InMemoryRun-v1\qualified-input-import-v1\output-v1";
 static (BacktestingPreparedSavedConfiguration Config,BacktestingPreparedSessionPayload Payload) Fixture()=>
 (JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(Path.Combine(Input,"configuration.json")))!,JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(Path.Combine(Input,"prepared-session.json")))!);
 [Theory][InlineData("MorningBull")][InlineData("MorningBear")][InlineData("AfternoonBullFade")][InlineData("AfternoonBearExtension")]
 public async Task Strategy_edit_reopens_and_reaches_actual_resident_reader_and_Regime(string strategy)
 {
  var (original,payload)=Fixture();var definition=original.Definition with{ProfileId=Guid.NewGuid(),Revision=1};
  var store=new Store();var input=new BacktestingPreparedTrustedInputCatalog(new Dictionary<string,ImmutableArray<BacktestingPreparedSessionPayload>>{{"fixture",[payload]}});
  await using var resident=new BacktestingResidentSession(TimeProvider.System);var coordinator=new BacktestingPreparedConfigurationCoordinator(store,resident,[input]);
  await coordinator.ApplyAsync(new(Guid.NewGuid(),0,definition,payload.SessionDate,[strategy],"fixture"),true,default);
  var old=definition.Strategies.Single(x=>x.Strategy==strategy);var start=old.Window.StartInclusive.AddMinutes(1);var end=old.Window.EndExclusive.AddMinutes(-1);
  var next=definition with{Revision=2,Strategies=definition.Strategies.Select(x=>x.Strategy==strategy?x with{Enabled=false,Window=x.Window with{StartInclusive=start,EndExclusive=end}}:x).ToImmutableArray()};
  var impact=await coordinator.ImpactAsync(new(Guid.NewGuid(),1,next,payload.SessionDate,[strategy]),default);Assert.Equal("BindingsOnly",impact.Action);Assert.False(impact.RequiresPreparation);Assert.True(impact.CanApply);Assert.Equal(2,impact.ProposedRevision);
  var result=await coordinator.ApplyAsync(new(Guid.NewGuid(),1,next,payload.SessionDate,[strategy]),false,default);Assert.Equal("BindingsOnly",result.Action);Assert.Equal(0,result.PreparedSessions);
  var reopened=await new BacktestingPreparedConfigurationCoordinator(store,resident,[]).SelectedAsync(default);Assert.Equal(2,reopened!.Configuration.Definition.Revision);
  var edited=await store.LoadSessionAsync(definition.ProfileId,2,payload.SessionDate);var binding=edited.StrategyBindings.Single(x=>x.Strategy==strategy);
  Assert.Equal(BacktestingPreparedConfigurationValidation.WindowNs(payload.SessionDate,start,old.Window.TimeZone),binding.WindowStartNs);Assert.False(edited.StrategyTemplates.Single(x=>x.Strategy==strategy).Configuration.Value!.Enabled.Value!.Value);
  Assert.Equal(JsonSerializer.Serialize(payload.ReplayRecords),JsonSerializer.Serialize(edited.ReplayRecords));Assert.Equal(JsonSerializer.Serialize(payload.PriorHistory),JsonSerializer.Serialize(edited.PriorHistory));Assert.True(original.Definition.Strategies.Single(x=>x.Strategy==strategy).Enabled);
  var context=new BacktestingPreparedResidentContext(Guid.NewGuid(),definition.ProfileId,2,payload.SessionDate,result.Selection.Configuration.Sessions.Single().PayloadSha256,edited,1,next);
  var readerType=typeof(BacktestingPreparedWorkflowRunnerFactory).Assembly.GetType("TomasAI.IFM.Application.Backtesting.Resident.Runner.ResidentPreparedSourceView",true)!;
  var reader=Activator.CreateInstance(readerType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[context,null,ImmutableArray.Create(strategy)],null)!;
  var instrument=(EsDailyField<EsDailyInstrumentSession>)readerType.GetMethod("InstrumentAt")!.Invoke(reader,[edited.ReplayRecords[0]])!;
  var code=Enum.Parse<EsDailyStrategyCode>(strategy);var snapshot=new EsDailyStrategySnapshot{Identity=new(new("Test"),"Unit","Unit",Guid.NewGuid(),"eval","snapshot","group",code,"Daily","test"),InstrumentSession=instrument,Configuration=edited.StrategyTemplates.Single(x=>x.Strategy==strategy).Configuration,ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){SignalCreatedNs=N(binding.WindowStartNs+1000000000)})};
  var disabled=EsDailySnapshotStages.Regime(snapshot);Assert.Equal("RD.TARGET_DISABLED",disabled.ReasonCode);
  var outside=EsDailySnapshotStages.Regime(snapshot with{ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){SignalCreatedNs=N(binding.WindowStartNs-1)})});Assert.Equal("RD.OUTSIDE_ENTRY_WINDOW",outside.ReasonCode);
  Assert.Null(edited.StrategyTemplates.Single(x=>x.Strategy==strategy).Configuration.SourceReceipt);Assert.Contains("revision 2",edited.StrategyTemplates.Single(x=>x.Strategy==strategy).Configuration.Reason);
  var restored=next with{Revision=3,Strategies=next.Strategies.Select(x=>x.Strategy==strategy?x with{Enabled=true}:x).ToImmutableArray()};await coordinator.ApplyAsync(new(Guid.NewGuid(),2,restored,payload.SessionDate,[strategy]),false,default);var restoredData=await store.LoadSessionAsync(definition.ProfileId,3,payload.SessionDate);var restoredTemplate=restoredData.StrategyTemplates.Single(x=>x.Strategy==strategy);Assert.True(restoredTemplate.Configuration.Value!.Enabled.Value!.Value);Assert.Equal(JsonSerializer.Serialize(payload.StrategyTemplates.Single(x=>x.Strategy==strategy).Catalog),JsonSerializer.Serialize(restoredTemplate.Catalog));Assert.Equal(JsonSerializer.Serialize(payload.StrategyTemplates.Single(x=>x.Strategy==strategy).Configuration.Value! with{Enabled=restoredTemplate.Configuration.Value.Enabled}),JsonSerializer.Serialize(restoredTemplate.Configuration.Value));
  var fullWindow=definition with{Revision=4};var restoredWindow=await coordinator.ApplyAsync(new(Guid.NewGuid(),3,fullWindow,payload.SessionDate,[strategy]),false,default);Assert.Equal(0,restoredWindow.PreparedSessions);var fullData=await store.LoadSessionAsync(definition.ProfileId,4,payload.SessionDate);Assert.Equal(payload.StrategyBindings.Single(x=>x.Strategy==strategy).WindowStartNs,fullData.StrategyBindings.Single(x=>x.Strategy==strategy).WindowStartNs);Assert.Equal(payload.StrategyBindings.Single(x=>x.Strategy==strategy).WindowEndNs,fullData.StrategyBindings.Single(x=>x.Strategy==strategy).WindowEndNs);
  var check=outside.Checks.Single(x=>x.RuleCode=="RD.ORIGINAL_SIGNAL_WINDOW");var required=JsonSerializer.Serialize(check.Required,EsDailySnapshotJson.CreateOptions());Assert.Contains(binding.WindowStartNs.ToString(),required);Assert.Contains(binding.WindowEndNs.ToString(),required);
 }
 static EsDailyField<EsDailyNumber> N(long value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"ns","Unit",value.ToString()));
 sealed class Store:IBacktestingPreparedStore
 {
  public BacktestingPreparedStoreSelection? Current;public int Writes;public int Reads;public int PayloadReads;readonly List<BacktestingPreparedSavedConfiguration> configs=[];readonly Dictionary<string,BacktestingPreparedSessionPayload> payloads=[];
  public void Seed(BacktestingPreparedSavedConfiguration config,BacktestingPreparedSessionPayload payload){configs.Add(config);payloads[config.Sessions.Single().PayloadSha256]=payload;Current=new(1,config);}
  public Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken token=default){Reads++;return Task.FromResult(Current);}
  public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken token=default){Reads++;return Task.FromResult<IReadOnlyList<BacktestingPreparedSavedConfiguration>>(configs.ToArray());}
  public Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid profileId,long revision,DateOnly session,CancellationToken token=default){PayloadReads++;return Task.FromResult(payloads[configs.Single(x=>x.Definition.ProfileId==profileId&&x.Definition.Revision==revision).Sessions.Single(x=>x.SessionDate==session).PayloadSha256]);}
  public Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long expected,BacktestingPreparedSavedConfiguration config,ImmutableArray<BacktestingPreparedSessionPayload> data,CancellationToken token=default)
  {Assert.Equal(expected,Current?.SelectionVersion??0);foreach(var p in data)payloads[BacktestingPreparedPayloadEncoding.Sha256(p)]=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(BacktestingPreparedPayloadEncoding.Encode(p))!;configs.RemoveAll(x=>x.Definition.ProfileId==config.Definition.ProfileId&&x.Definition.Revision==config.Definition.Revision);configs.Add(JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(JsonSerializer.Serialize(config))!);Writes++;Current=new((Current?.SelectionVersion??0)+1,config);return Task.FromResult(Current);}
  public Task<BacktestingPreparedStoreSelection> SelectAsync(long expected,Guid id,long revision,DateOnly day,ImmutableArray<string> strategies,CancellationToken token=default)=>SaveCompletedAsync(expected,configs.Single(x=>x.Definition.ProfileId==id&&x.Definition.Revision==revision) with{SelectedSessionDate=day,SelectedStrategies=strategies},[],token);
 }
}
