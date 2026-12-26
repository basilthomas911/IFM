using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeJournal;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using System.Text.Json;
public sealed class FinancialNativeCompositionTests
{
 sealed class Reader:IEsDailyBoundedOriginalJournalReader
 {
  public EsDailyJournalReadLimits Limits{get;}=new(32,8,4,16,4096,8192,16384,32768,16,10000);
  public int Reads;
  public Task<long> HeadAsync(string s,CancellationToken t){Reads++;throw new Exception("No component database access");}
  public Task<EsDailyBoundedSourcePage> ReadAsync(string s,long a,long b,CancellationToken t){Reads++;throw new Exception("No component database access");}
 }
 sealed class Native(Guid generation):IReplayMarketEpoch
 {
  public Guid Generation=>generation;public bool Disposed;
  public void Register(uint a,ushort b,string c,long d,bool e){}public void RegisterSource(uint a,ReadOnlySpan<uint> b){}
  public void AdvanceClock(DateTimeOffset a){}public void CompleteWarmup(uint a){}public void StopAdmission(){}
  public ReplayPublications Apply(ReplayMarketFrame f)=>new(0,false,default,default);public void Acknowledge(ulong a){}
  public void Dispose()=>Disposed=true;
 }
 sealed class Fixture:IAsyncDisposable
 {
  public readonly Reader Reader=new();public readonly SnapshotFinancialClock Clock;public readonly NativeJournalBinding Binding;
  public readonly EsDailySessionDefinition Source;public readonly Native Native;public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-financial-compose-"+Guid.NewGuid().ToString("N"));
  public Fixture()
  {
   EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",s);
   var run=Guid.NewGuid();var gen=Guid.NewGuid();Clock=new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),run,gen,new(16,64),_=>ValueTask.CompletedTask,1000);
   Binding=new(run,3,gen,Guid.NewGuid(),new(Guid.NewGuid(),new(2026,11,4),"ES20261218","SyntheticControlled.v1"),Guid.NewGuid(),1,123,1,0,0,32,1);
   Source=new(){Id=Binding.Session,Revision=1,Activation=new(){SourceEpoch=Binding.JournalEpoch,CaptureOnly=true}};Native=new(gen);Directory.CreateDirectory(Root);
  }
  public FinancialNativeSourceOwners Create()
  {
   var bytes=JsonSerializer.SerializeToUtf8Bytes(new{schema="ES.Daily.NativeFactCalibrationInput.v1",classification="SyntheticControlled",contract=Binding.Session.Contract,valueDate="2026-11-04",originalSourceSha256=new string('a',64),rows=new[]{new{rawOrdinal=1407,atr14=20}}});
   var path=Path.Combine(Root,"calibration.json");File.WriteAllBytes(path,bytes);
   return new(Clock,Native,Binding,new(null!,null!,null!,Clock),Source,Reader,new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes)),Root,new('a',64),4096,32);
  }
  public async ValueTask DisposeAsync(){await Clock.DisposeAsync();foreach(var p in Directory.EnumerateFiles(Root))File.Delete(p);Directory.Delete(Root);}
 }
 [Fact]public async Task Actual_bridge_instance_is_shared_by_both_ports_without_starting_source_or_financial_owners()
 {
  await using var f=new Fixture();using(var owners=f.Create()){Assert.Same(owners.ObservedEpoch,owners.NativeEpoch);Assert.Same(owners.NativeEpoch,owners.OrderedSourceConsumer);Assert.Empty(owners.ObservedEpoch.Acknowledged);Assert.Equal(0,f.Reader.Reads);Assert.False(f.Native.Disposed);}Assert.True(f.Native.Disposed);
 }
 [Fact]public async Task Same_epoch_on_another_native_instance_cannot_replace_actual_process_owner()
 {
  await using var f=new Fixture();using var owners=f.Create();owners.RequireActualNativeOwner(f.Native);
  using var foreign=new Native(f.Native.Generation);Assert.Throws<InvalidDataException>(()=>owners.RequireActualNativeOwner(foreign));Assert.Equal(0,f.Reader.Reads);
 }
 [Theory][InlineData("clock")][InlineData("session")][InlineData("epoch")][InlineData("capture")][InlineData("revision")][InlineData("limits")]
 public async Task Foreign_clock_source_or_bounds_fail_before_any_source_read(string problem)
 {
  await using var f=new Fixture();var b=f.Binding;var s=f.Source;
  if(problem=="clock")b=b with{WorkerGeneration=Guid.NewGuid()};if(problem=="session")s=s with{Id=s.Id with{ScopeId=Guid.NewGuid()}};
  if(problem=="epoch")s=s with{Activation=s.Activation with{SourceEpoch=Guid.NewGuid()}};if(problem=="capture")s=s with{Activation=s.Activation with{CaptureOnly=false}};
  if(problem=="revision")s=s with{Revision=0};if(problem=="limits")b=b with{MaximumFrames=1000001};
  Assert.Throws<InvalidDataException>(()=>FinancialNativeSourceOwners.RequireSourceBinding(f.Clock,b,s,f.Reader.Limits));Assert.Equal(0,f.Reader.Reads);Assert.False(f.Native.Disposed);
 }
 [Fact]public async Task Native_input_and_original_journal_capacity_are_distinct_bounds()
 {
  await using var f=new Fixture();FinancialNativeSourceOwners.RequireSourceBinding(f.Clock,f.Binding with{MaximumFrames=33},f.Source,f.Reader.Limits);Assert.Equal(0,f.Reader.Reads);
 }
 [Fact]public async Task Unconfirmed_actual_Apply_prevents_native_and_calibration_disposal()
 {
  await using var f=new Fixture();var owners=f.Create();owners.NativeEpoch.Apply(new(){Source=1,Sequence=1,Ordinal=1407,Instrument=123,Publisher=1,ProviderSequence=17,EventNs=1000,ReceiveNs=1100,AvailableNs=1200,Price=6000000000000,TradeSize=1});
  Assert.Throws<InvalidOperationException>(owners.Dispose);Assert.False(f.Native.Disposed);Assert.Throws<IOException>(()=>File.WriteAllText(Path.Combine(f.Root,"calibration.json"),"changed"));
  owners.NativeEpoch.Acknowledge(1);owners.Dispose();Assert.True(f.Native.Disposed);Assert.Equal(0,f.Reader.Reads);
 }
}
