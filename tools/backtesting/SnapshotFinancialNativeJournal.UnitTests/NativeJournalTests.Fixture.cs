using System.Buffers.Binary;
using Ifm.SnapshotFinancialNativeJournal;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Time;

public sealed partial class NativeJournalTests
{
 static readonly DateTime At=new(2026,11,4,14,33,0,DateTimeKind.Utc);
 static readonly long Ns=(At.Ticks-DateTime.UnixEpoch.Ticks)*100+17;
 sealed class Clock:TimeProvider,IMessageFrameClockIdentity
 {
  public Guid? RunId{get;}=Guid.NewGuid();public Guid? Generation{get;}=Guid.NewGuid();public Guid? ReplayFrameId{get;}=Guid.NewGuid();
  public string ClockDomainId=>"ControlledActualFrame";public override DateTimeOffset GetUtcNow()=>TomasAI.IFM.Application.Backtesting.Replay.ReplayInputMerge.ClockInstant(Ns+100);
  public IDisposable EnterReplayFrame(Guid r,Guid g,Guid f)=>throw new NotSupportedException();
 }
 sealed class Native(Guid generation):IReplayMarketEpoch
 {
  public Guid Generation=>generation;public ReplayPublications Publications;public int Applies,Acks;public bool FailAck,Disposed;
  public void Register(uint a,ushort b,string c,long d,bool e){}public void RegisterSource(uint a,ReadOnlySpan<uint> b){}
  public void AdvanceClock(DateTimeOffset a){}public void CompleteWarmup(uint a){}public void StopAdmission(){}
  public ReplayPublications Apply(ReplayMarketFrame f){Applies++;return Publications;}
  public void Acknowledge(ulong s){if(FailAck)throw new IOException("Controlled ACK failure");Acks++;}
  public void Dispose()=>Disposed=true;
 }
 sealed class Writer:IOriginalNativeJournalWriter
 {
  public int Calls;public Func<IReadOnlyList<GenerateFuturesItiSignalCommand>,ValueTask<IReadOnlyList<EsDailyCommittedExitFrame>>> Write= _=>throw new NotImplementedException();
  public ulong ActualRawOrdinal;
  public ValueTask<IReadOnlyList<EsDailyCommittedExitFrame>> AppendAndLocateAsync(ReplayMarketFrame input,IReadOnlyList<GenerateFuturesItiSignalCommand> s,CancellationToken t){Calls++;ActualRawOrdinal=input.Ordinal;return Write(s);}
 }
 sealed class Fixture
 {
  public Clock Clock=new();public Native Native;public Writer Writer=new();public NativeJournalBinding Binding;public ObservedNativeJournalEpoch Epoch;
  public ReplayMarketFrame Input=new(){Source=1,Sequence=1,Ordinal=1407,Instrument=123,Publisher=1,ProviderSequence=987,EventNs=Ns,ReceiveNs=Ns+50,AvailableNs=Ns+100,Price=6000250000000,TradeSize=7};
  public Fixture(int maximum=4)
  {
   Native=new(Clock.Generation!.Value);Binding=new(Clock.RunId!.Value,1,Native.Generation,Guid.NewGuid(),new(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1"),Guid.NewGuid(),1,123,1,0,0,maximum,1);
   Native.Publications=new(1,false,Publication(Native.Generation,Binding.NativeTradeEpoch),default);
   Writer.Write=s=>ValueTask.FromResult<IReadOnlyList<EsDailyCommittedExitFrame>>(s.Select(Original).ToArray());
   Epoch=new(Native,Clock,Binding,Writer);
  }
  public GenerateFuturesItiSignalCommand Command(long ordinal=1347)
  {
   var cursor=new FuturesItiSourceCursor("GLBX.MDP3",1,123,Binding.NativeTradeEpoch,ordinal,987,At,DateTime.UnixEpoch.AddTicks((Ns+50)/100));
   var s=new GenerateFuturesItiSignalCommand(Binding.Session.Contract,Binding.Session.Date,TimeFrameType.Daily,At,6000.25,0){InputsFrozen=true,SourceCursor=cursor,CommandId=EsDailyNativeCommandFactory.SourceIdentity(Binding.Session.Contract,Binding.Session.Date,cursor),MorningObservation=new(){SourceId=Guid.NewGuid(),TradeUsable=true,ContractVerified=true,Size=7,EventTimestampNanoseconds=Ns}};
   MessageOrigins.ForPublication(s,Clock,causationId:Guid.NewGuid());return s;
  }
  public EsDailyCommittedExitFrame Original(GenerateFuturesItiSignalCommand s)=>new(Binding.Session,Binding.JournalEpoch,new(1,Ns,6000.25m,7,false,1,false,-1){OriginalNativeEpoch=s.SourceCursor!.Epoch,OriginalNativeOrdinal=s.SourceCursor.Ordinal,OriginalNativeObservationId=s.CommandId},Guid.Parse("c71e2d6a-8beb-4469-b66a-a80fa729a6da"),3);
 }
 static unsafe LivePublication Publication(Guid worker,Guid tradeEpoch)
 {
  var w=worker.ToByteArray();var e=tradeEpoch.ToByteArray();var p=new LivePublication{Size=656,Flags=5,Update=3};
  p.Source.Size=128;p.Source.Kind=2;p.Source.Instrument=123;p.Source.Lane=MarketDataLane.FuturesGlbx;
  p.Source.GenerationLow=BinaryPrimitives.ReadUInt64LittleEndian(w);p.Source.GenerationHigh=BinaryPrimitives.ReadUInt64LittleEndian(w.AsSpan(8));p.Source.Fields[4]=1;
  p.Fields[0]=20261104;p.Fields[14]=987;p.Fields[15]=Ns/100;p.Fields[16]=(Ns+50)/100;p.Fields[17]=6000250000000;p.Fields[18]=7;
  p.Fields[22]=BinaryPrimitives.ReadInt64LittleEndian(e);p.Fields[23]=BinaryPrimitives.ReadInt64LittleEndian(e.AsSpan(8));p.Fields[24]=1347;p.Fields[63]=(Ns+199)/100;return p;
 }
}
