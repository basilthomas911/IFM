using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPreparationController;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class PreparationOwnedGuards
{
 static readonly string Packet=Path.GetFullPath(".artifacts/sp11c/prepared-normal-owned-v1/20261220T094844772719Z",FindRepo());
 static string FindRepo(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null){if(Directory.Exists(Path.Combine(d.FullName,"tools/backtesting/SnapshotPreparationController")))return d.FullName;d=d.Parent;}throw new Exception("Repo required");}
 static PreparationOwnerAdmission Admission()=>WorkerV2Files.ReadJson<PreparationOwnerAdmission>(Path.Combine(Packet,"preparation-owner-admission-DRAFT.json"),1048576);
 [Fact]public void Frozen_actual_profile_is_nonfinancial_and_holds_the_exact_133_input_contract(){var a=Admission();var p=PreparationComponentProfile.Read(a.ComponentProfile);var r=PreparationInputs.Read(a.SourceArtifact,a.InputRoot,p);Assert.False(a.RootAdmitted);Assert.Equal(64,p.Binding.Resources.DatabaseConnections);Assert.Equal(133,r.Recipe.Rows.Length);Assert.False(p.Binding.Capability.AllowFinancialCommit);Assert.Equal("Backtesting",a.NormalEnvironment);}
 [Fact]public async Task False_admission_rejects_before_reading_any_owner_configuration_or_creating_resources(){var a=Admission();var pin=Pin(Path.Combine(Packet,"preparation-owner-admission-DRAFT.json"));var error=await Assert.ThrowsAsync<InvalidDataException>(()=>PreparationOwnerRunner.ExecuteAsync(pin,new("NoSuchOwnedConfiguration",1,new('a',64)),"NoSuchOutput",default));Assert.Contains("ROOT_ADMISSION_REQUIRED",error.Message);}
 [Theory][InlineData("ioTimeout")][InlineData("phaseTimeout")][InlineData("queueItems")][InlineData("processMemoryBytes")][InlineData("originalRetentionBytes")][InlineData("unknown")]
 public void Every_unlisted_resource_delta_rejects(string field){var a=Admission();var p=PreparationComponentProfile.Read(a.ComponentProfile);var before=WorkerV2Files.Read(p.ResourceProfile.Manifest.Resources.Path,1048576);var candidate=JsonNode.Parse(WorkerV2Files.Read(p.Preparation.Resources.Path,1048576))!;candidate["limits"]![field]=1;Assert.Throws<InvalidDataException>(()=>PreparationResourcePolicy.RequireExactReduction(before,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(candidate)));}
 [Fact]public void Exact_reduction_does_not_mutate_original_json(){var p=PreparationComponentProfile.Read(Admission().ComponentProfile);var before=WorkerV2Files.Read(p.ResourceProfile.Manifest.Resources.Path,1048576);var copy=before.ToArray();PreparationResourcePolicy.RequireExactReduction(before,WorkerV2Files.Read(p.Preparation.Resources.Path,1048576));Assert.Equal(copy,before);}
 [Fact]public void Genuine_nats_consumer_resolves_with_replay_clock_and_explicit_logger_without_connecting()
 {
  var clock=new TomasAI.IFM.Application.Backtesting.Replay.ReplayTimeProvider(new DateTimeOffset(2026,11,4,14,32,59,TimeSpan.Zero),new(Guid.NewGuid(),1));var barrier=new TomasAI.IFM.Application.Backtesting.Replay.ReplayCausalBarrier(clock.Identity);var causal=new TomasAI.IFM.Application.Backtesting.Replay.ReplayCausalWorkRegistry(clock,barrier,100,8);var p=PreparationComponentProfile.Read(Admission().ComponentProfile);var manager=new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager();
  var options=new Ifm.SnapshotPreparedHistoryNormalRoot.PreparedLogicalNatsOptions("nats://127.0.0.1:14222",manager,TimeProvider.System,clock,causal,p.Manifest.Nats,p.Binding.Resources,"ControlledNoConnection");var services=new ServiceCollection();services.AddSingleton<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsConsumerOptions>(options);services.AddSingleton<TimeProvider>(clock);services.AddSingleton(manager);services.AddSingleton<Microsoft.Extensions.Logging.ILogger>(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);using var provider=services.BuildServiceProvider();var consumer=ActivatorUtilities.CreateInstance<TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsActorConsumer>(provider);Assert.Null(manager.BoundEndpoint);consumer.DisposeAsync().AsTask().GetAwaiter().GetResult();manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
 }
 static WorkerPinnedFile Pin(string path){var b=WorkerV2Files.Read(path,1048576);return new(path,b.Length,WorkerV2Files.Hash(b));}
}
