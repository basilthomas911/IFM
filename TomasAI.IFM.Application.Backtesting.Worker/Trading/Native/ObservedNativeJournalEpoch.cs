using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;

/// <summary>Observes actual Apply/ACK calls. Separate owners must qualify OS identity and financial authority.</summary>
public sealed partial class ObservedNativeJournalEpoch:IReplayMarketEpoch,IEsDailyOrderedSourceConsumer
{
 readonly object gate=new();readonly IReplayMarketEpoch native;readonly IOriginalNativeJournalWriter journal;
 readonly TimeProvider clock;readonly NativeJournalBinding binding;readonly List<NativeAcknowledgedJournalFrame> acknowledged=[];
 Pending? pending;bool stopped,disposed;ulong lastAcknowledged,lastRaw;
 sealed record Expected(Guid Epoch,long Ordinal,long ProviderSequence,decimal Price,uint Size,DateTime Event,DateTime Receive);
 sealed class Pending(ReplayMarketFrame input,string hash)
 {
  public ReplayMarketFrame Input{get;}=input;public string InputHash{get;}=hash;public bool Failed,Appending,Observed;public Guid? ReplayFrameId;
  public ImmutableArray<string> PublicationHashes=[];public readonly Dictionary<(Guid,long),Expected> Expected=[];
  public readonly Dictionary<(Guid,long),OriginalNativeJournalAssociation> Committed=[];
 }
 public ObservedNativeJournalEpoch(IReplayMarketEpoch native,TimeProvider clock,NativeJournalBinding binding,IOriginalNativeJournalWriter journal)
 {
  if(binding.RunId==Guid.Empty||binding.ControlGeneration<=0||binding.WorkerGeneration==Guid.Empty||binding.NativeTradeEpoch==Guid.Empty||
   binding.JournalEpoch==Guid.Empty||binding.Session.Contract is not{Length:10}||!binding.Session.Contract.StartsWith("ES",StringComparison.Ordinal)||
   !DateOnly.TryParseExact(binding.Session.Contract[2..],"yyyyMMdd",out _)||binding.Session.Date==default||binding.InitialAcknowledgedSequence==ulong.MaxValue||binding.InitialRawOrdinal==ulong.MaxValue||binding.Source==0||binding.Instrument==0||binding.Publisher==0||
   binding.MaximumFrames is <1 or >1000000||binding.MaximumCommandsPerFrame is <1 or >64||native.Generation!=binding.WorkerGeneration||
   clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity identity||identity.RunId!=binding.RunId||identity.Generation!=binding.WorkerGeneration)
   throw new InvalidDataException("NATIVE.JOURNAL.EXPLICIT_OWNED_BINDING_REQUIRED");
  this.native=native;this.clock=clock;this.binding=binding;this.journal=journal;
  lastAcknowledged=binding.InitialAcknowledgedSequence;lastRaw=binding.InitialRawOrdinal;
 }
 public NativeJournalBinding Binding=>binding;
 /// <summary>Actual successful Apply input; does not claim native acknowledgment.</summary>
 public ReplayMarketFrame? CurrentAppliedInput{get{lock(gate)return pending is{Observed:true,Failed:false}?pending.Input:null;}}
 /// <summary>Original database associations already returned by the real ingress/readback, not an ACK.</summary>
 public ImmutableArray<OriginalNativeJournalAssociation> CurrentCommittedOriginals
 {get{lock(gate)return pending is{Observed:true,Failed:false,Appending:false} work&&work.Expected.Count==work.Committed.Count?work.Committed.Values.OrderBy(x=>x.NativeOrdinal).ToImmutableArray():[];}}
 public Guid Generation=>native.Generation;
 public ulong LastObservedAcknowledgedSequence{get{lock(gate)return lastAcknowledged;}}
 public bool HasUnconfirmedFrame{get{lock(gate)return pending is not null;}}
 public ImmutableArray<NativeAcknowledgedJournalFrame> Acknowledged{get{lock(gate)return acknowledged.ToImmutableArray();}}
 static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 static readonly JsonSerializerOptions RawJson=new(){IncludeFields=true};
 static string InputHash(ReplayMarketFrame input)=>Hash(JsonSerializer.SerializeToUtf8Bytes(input,RawJson));
 void Active(){ObjectDisposedException.ThrowIf(disposed,this);if(stopped)throw new InvalidOperationException("NATIVE.JOURNAL.SEALED");}
 public void Register(uint instrument,ushort publisher,string contract,long tickNanounits,bool sessionVwap){lock(gate){Active();native.Register(instrument,publisher,contract,tickNanounits,sessionVwap);}}
 public void RegisterSource(uint source,ReadOnlySpan<uint> instruments){lock(gate){Active();native.RegisterSource(source,instruments);}}
 public void AdvanceClock(DateTimeOffset utc){lock(gate){Active();native.AdvanceClock(utc);}}
 public void CompleteWarmup(uint instrument){lock(gate){Active();native.CompleteWarmup(instrument);}}
 public void StopAdmission(){lock(gate){ObjectDisposedException.ThrowIf(disposed,this);stopped=true;native.StopAdmission();}}
 public void Dispose(){lock(gate){if(disposed)return;if(pending is not null)throw new InvalidOperationException("NATIVE.JOURNAL.UNCONFIRMED_FRAME_MUST_BE_RETAINED");disposed=true;native.Dispose();}}
}
