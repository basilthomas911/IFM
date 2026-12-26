using System.Reflection;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNativeJournalOwner;
using Ifm.SnapshotNativeJournalControllerObservation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.Identity;
namespace FirstActualRunRegressionTests;
public sealed class ActualConsumerAndInitializedSequenceTests
{
 [Fact]public async Task Actual_NatsActorConsumer_resolves_and_disposes_with_exact_caller_logger_without_starting_transport()
 {
  var services=new ServiceCollection();services.AddLogging();
  services.AddSingleton<INatsConsumerOptions>(new NatsConsumerOptions());
  services.AddTransient<NatsActorConsumer>();
  NativeJournalLoggerBinding.Install(services,NullLogger.Instance);
  await using var provider=services.BuildServiceProvider();
  Assert.Same(NullLogger.Instance,provider.GetRequiredService<ILogger>());
  Assert.IsType<NatsActorConsumer>(provider.GetRequiredService<NatsActorConsumer>());
 }
 [Fact]public void AddLogging_alone_does_not_provide_the_required_non_generic_logger()
 {
  var services=new ServiceCollection();services.AddLogging();services.AddSingleton<INatsConsumerOptions>(new NatsConsumerOptions());services.AddTransient<NatsActorConsumer>();
  using var provider=services.BuildServiceProvider();
  Assert.Contains("ILogger",Assert.Throws<InvalidOperationException>(()=>provider.GetRequiredService<NatsActorConsumer>()).Message);
 }
 public static IEnumerable<object[]> ActualNormalRoster()=>Enum.GetNames<SequenceName>().Select(n=>new object[]{"public."+n.ToLowerInvariant()});
 [Theory][MemberData(nameof(ActualNormalRoster))]
 public void Exact_normal_schema_sequence_at_untouched_start_is_metadata_only(string name)
 {
  Assert.True(NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(new(name,1,SequenceIdSettings.AllocationSize,1,false)));
 }
 [Theory][MemberData(nameof(ActualNormalRoster))]
 public void Every_normal_identifier_including_financial_ones_rejects_any_allocation_or_modified_definition(string name)
 {
  var initial=new SourceJournalSequenceObservation(name,1,100,1,false);
  foreach(var changed in new[]{initial with{Called=true},initial with{LastValue=101},initial with{Start=2},initial with{Increment=1},initial with{Increment=101}})
   Assert.False(NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(changed));
 }
 [Theory][InlineData("public.unknown_sequence")][InlineData("other.fund_fundid")][InlineData("public.Fund_FundId")]
 public void Unknown_or_foreign_schema_is_never_untouched_normal_metadata(string name)=>Assert.False(NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(new(name,1,100,1,false)));
 [Fact]public void Same_SourceId_rules_are_preserved_and_unused_WAL_must_remain_uncalled()
 {
  foreach(var name in new[]{"public.entity_type_id_entitytypeid_seq","public.event_name_id_eventnameid_seq","public.event_log_eventversion_seq"})
   Assert.True(NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(new(name,1,1,27,true)));
  Assert.False(NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(new("public.futures_iti_input_journal_input_id_seq",1,1,1,true)));
 }
 [Fact]public void Roster_and_shape_match_actual_normal_SchemaDb_CreateAll_definitions()
 {
  var t=typeof(TomasAI.IFM.Application.Storage.SequenceIdDb.Schema.SequenceIdSchemaDb);
  var definitions=(Array)t.GetMethod("BuildDefinitions",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,null)!;
  var descriptions=definitions.Cast<object>().Select(d=>d.GetType().GetProperties().Select(p=>p.GetValue(d)?.ToString()).Where(s=>s is not null).ToArray()).ToArray();
  foreach(var name in Enum.GetNames<SequenceName>())
   Assert.Contains(descriptions,d=>d.Any(s=>s!.Contains("CREATE SEQUENCE IF NOT EXISTS public."+name,StringComparison.Ordinal)&&s.Contains("START WITH 1",StringComparison.Ordinal)&&s.Contains("INCREMENT BY 100",StringComparison.Ordinal)));
 }
 [Fact]public void Selected_SQL_scan_delta_changes_only_exact_sequence_classification_call()
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!Directory.Exists(Path.Combine(root.FullName,"tools/backtesting/SnapshotNativeJournalControllerObservationSequenceDelta")))root=root.Parent;
  var original=File.ReadAllText(Path.Combine(root!.FullName,"tools/backtesting/SnapshotNativeJournalControllerObservation/NativeJournalBoundInspection.cs"));
  var delta=File.ReadAllText(Path.Combine(root.FullName,"tools/backtesting/SnapshotNativeJournalControllerObservationSequenceDelta/NativeJournalBoundInspection.cs"));
  Assert.Equal(original.Replace("\r\n","\n"),delta.Replace("NativeJournalInitializedSequences.IsSourceOrUntouchedNormalSequence(item)","NativeJournalPostgresObservation.IsSourceSequence(item)").Replace("\r\n","\n"));
 }
}
