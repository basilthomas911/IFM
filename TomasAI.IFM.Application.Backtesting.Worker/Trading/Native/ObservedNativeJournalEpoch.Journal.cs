using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;
public sealed partial class ObservedNativeJournalEpoch
{
 public async ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources,CancellationToken token)
 {
  var origin=EsDailyFactsOnlyOrigin.Require(clock,sources);Pending work;
  var hashes=new Dictionary<(Guid,long),string>();
  lock(gate)
  {
   Active();work=pending??throw new InvalidDataException("NATIVE.JOURNAL.SOURCE_WITHOUT_APPLY");
   if(work.Failed||work.Appending||sources.Count>binding.MaximumCommandsPerFrame||
    origin.OriginatedAtUtc!=ReplayInputMerge.ClockInstant(work.Input.AvailableNs)||
    work.ReplayFrameId is{} priorFrame&&origin.ReplayFrameId!=priorFrame)throw new InvalidDataException("NATIVE.JOURNAL.SOURCE_SCOPE_OR_BOUND");
   work.ReplayFrameId=origin.ReplayFrameId;
   foreach(var source in sources)
   {
    var c=source.SourceCursor;var raw=source.EsDailyInputs?.Observation??source.MorningObservation;
    if(c is null||!work.Expected.TryGetValue((c.Epoch,c.Ordinal),out var expected)||!source.InputsFrozen||!double.IsFinite(source.FuturesPrice)||
     source.TimePeriod!=TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily||
     source.ContractId!=binding.Session.Contract||source.ValueDate!=binding.Session.Date||c.Dataset!="GLBX.MDP3"||
     c.InstrumentId!=binding.Instrument||c.PublisherId!=binding.Publisher||c.SourceSequence!=expected.ProviderSequence||
     c.EventAtUtc!=expected.Event||c.ReceivedAtUtc!=expected.Receive||source.Timestamp!=expected.Event||
     (decimal)source.FuturesPrice!=expected.Price||source.CommandId!=EsDailyNativeCommandFactory.SourceIdentity(source.ContractId,source.ValueDate,c)||
     raw is not{TradeUsable:true,ContractVerified:true,SourceId:var id}||id==Guid.Empty||raw.Size!=expected.Size||raw.EventTimestampNanoseconds!=work.Input.EventNs)
     throw new InvalidDataException("NATIVE.JOURNAL.COMMAND_NOT_FROM_ACTUAL_PUBLICATION");
    var hash=Hash(MessagePackSerializer.Serialize(source));
    if(!hashes.TryAdd((c.Epoch,c.Ordinal),hash))throw new InvalidDataException("NATIVE.JOURNAL.DUPLICATE_COMMAND");
    if(work.Committed.TryGetValue((c.Epoch,c.Ordinal),out var prior)&&prior.CommandSha256!=hash)throw new InvalidDataException("NATIVE.JOURNAL.SOURCE_MUTATED");
   }
   if(hashes.Keys.All(work.Committed.ContainsKey))return;
   if(hashes.Keys.Any(work.Committed.ContainsKey))throw new InvalidDataException("NATIVE.JOURNAL.MIXED_COMMITTED_BATCH");
   work.Appending=true;
  }
  try
  {
   var originals=await journal.AppendAndLocateAsync(work.Input,sources,token).ConfigureAwait(false);
   lock(gate)
   {
    if(!ReferenceEquals(work,pending)||work.Failed||originals.Count!=sources.Count)throw new InvalidDataException("NATIVE.JOURNAL.ORIGINAL_ROSTER_CHANGED");
    var associated=new List<OriginalNativeJournalAssociation>();
    foreach(var source in sources)
    {
     var c=source.SourceCursor!;var matches=originals.Where(x=>x.Frame.OriginalNativeEpoch==c.Epoch&&x.Frame.OriginalNativeOrdinal==c.Ordinal).ToArray();
     if(matches.Length!=1)throw new InvalidDataException("NATIVE.JOURNAL.ORIGINAL_NATIVE_ASSOCIATION_MISSING");
     var original=matches[0];var f=original.Frame;
     if(original.Session!=binding.Session||original.JournalEpoch!=binding.JournalEpoch||original.FramesObservedId==Guid.Empty||original.FramesObservedRevision<=0||
      f.SourceUnqualified||f.Ordinal<=0||f.OriginalNativeObservationId!=source.CommandId||f.EventNs!=work.Input.EventNs||
      f.Price!=(decimal)source.FuturesPrice||f.Size!=(source.EsDailyInputs?.Observation??source.MorningObservation)!.Size||
      Hash(MessagePackSerializer.Serialize(source))!=hashes[(c.Epoch,c.Ordinal)])throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_COMMITTED_ORIGINAL_MISMATCH");
     associated.Add(new(source.CommandId,hashes[(c.Epoch,c.Ordinal)],c.Epoch,c.Ordinal,f.EventNs,original));
    }
    foreach(var original in associated)work.Committed.Add((original.NativeEpoch,original.NativeOrdinal),original);
    work.Appending=false;
   }
  }
  catch{lock(gate){work.Failed=true;work.Appending=false;}throw;}
 }
 public void Acknowledge(ulong sequence)
 {
  lock(gate)
  {
   Active();var work=pending??throw new InvalidDataException("NATIVE.JOURNAL.NO_PENDING_ACK");
   if(sequence!=work.Input.Sequence||work.Failed||work.Appending||work.Expected.Count!=work.Committed.Count)
    throw new InvalidDataException("NATIVE.JOURNAL.COMMIT_BEFORE_ACK_REQUIRED");
   try{native.Acknowledge(sequence);}catch{work.Failed=true;throw;}
   acknowledged.Add(new(sequence,work.Input.Ordinal,work.Input.ProviderSequence,work.Input.EventNs,work.Input.ReceiveNs,work.Input.AvailableNs,
    work.InputHash,work.PublicationHashes,work.Committed.Values.OrderBy(x=>x.NativeOrdinal).ToImmutableArray(),work.ReplayFrameId));
   lastAcknowledged=sequence;lastRaw=work.Input.Ordinal;pending=null;
  }
 }
}
