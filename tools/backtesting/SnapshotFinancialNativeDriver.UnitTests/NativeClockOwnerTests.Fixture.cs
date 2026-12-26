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
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed partial class NativeClockOwnerTests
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
  public Guid Generation=>generation;public bool Disposed;public List<DateTimeOffset> Clocks=[];public bool RejectClock,RejectAck;public int InputAcks;public int Applies;public bool Stopped;
  public void Register(uint a,ushort b,string c,long d,bool e){}public void RegisterSource(uint a,ReadOnlySpan<uint> b){}
  public void AdvanceClock(DateTimeOffset a){if(RejectClock)throw new InvalidDataException("native-clock-rejected");Clocks.Add(a);}public void CompleteWarmup(uint a){}public void StopAdmission(){Stopped=true;}
  public ReplayPublications Apply(ReplayMarketFrame f){Applies++;return new(0,false,default,default);}public void Acknowledge(ulong a){if(RejectAck)throw new InvalidDataException("native-ack-rejected");InputAcks++;}
  public void Dispose()=>Disposed=true;
 }
 sealed class Fixture:IAsyncDisposable
 {
  public readonly Reader Reader=new();public readonly AttemptSupervisor Owner;public readonly FinancialCausalWorkRegistry Work;public readonly SnapshotFinancialClock Clock;public readonly NativeJournalBinding Binding;public bool PreserveFailedSourceRoot;
  public readonly EsDailySessionDefinition Source;public readonly Native Native;public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-financial-compose-"+Guid.NewGuid().ToString("N"));
  public Fixture(bool causal=false)
  {
   EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",s);
   var run=Guid.NewGuid();var gen=Guid.NewGuid();var p=new SupervisionProfile(new('a',64),"ControlledFinancialNativeFrame",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(run,3);FinancialCausalWorkRegistry? work=null;Clock=new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),run,gen,new(16,64),ct=>causal?work!.JoinCurrentFrameChildrenAsync(ct):ValueTask.CompletedTask,1000);Work=work=new(Clock,Owner,16,4,32);if(causal)Work.RequireFrames();
   Binding=new(run,3,gen,Guid.NewGuid(),new(Guid.NewGuid(),new(2026,11,4),"ES20261218","SyntheticControlled.v1"),Guid.NewGuid(),1,123,1,0,0,32,1);
   Source=new(){Id=Binding.Session,Revision=1,Activation=new(){SourceEpoch=Binding.JournalEpoch,CaptureOnly=true}};Native=new(gen);Directory.CreateDirectory(Root);
  }
  public FinancialNativeSourceOwners Create()
  {
   var bytes=JsonSerializer.SerializeToUtf8Bytes(new{schema="ES.Daily.NativeFactCalibrationInput.v1",classification="SyntheticControlled",contract=Binding.Session.Contract,valueDate="2026-11-04",originalSourceSha256=new string('a',64),rows=new[]{new{rawOrdinal=1407,atr14=20}}});
   var path=Path.Combine(Root,"calibration.json");File.WriteAllBytes(path,bytes);
   return new(Clock,Native,Binding,new(null!,null!,null!,Clock),Source,Reader,new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes)),Root,new('a',64),4096,32);
  }
  public async ValueTask DisposeAsync(){await Clock.DisposeAsync();await Owner.JoinAsync();Owner.Dispose();if(PreserveFailedSourceRoot)return;foreach(var p in Directory.EnumerateFiles(Root))File.Delete(p);Directory.Delete(Root);}
 }
}
