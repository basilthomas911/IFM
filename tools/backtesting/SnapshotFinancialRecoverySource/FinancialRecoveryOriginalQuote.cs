using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.FinancialPretradeController;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.SnapshotFinancialRecoverySource;
public sealed record FinancialRecoveryQuote(FinancialOwnedSubject Subject,long OriginalQuoteOrdinal,
 long EventNs,long ReceiveNs,long AvailableNs,decimal Bid,decimal Ask,int BidSize,int AskSize,uint OriginalProviderSequence,
 ushort PublisherId,uint InstrumentId,long LastAcknowledgedRawOrdinal,long LastAcknowledgedFrameSequence,
 long LastAcknowledgedAvailableNs,long PendingRequestedNs,Guid NativeTradeEpoch,Guid JournalEpoch,
 string OriginalSourceSha256,WorkerPinnedFile[] OriginalEvidence)
{
 public string Contract=>"FinancialRecoveryOriginalQuote.v1";
 public DateTimeOffset RecoveryBusinessUtc=>ReplayInputMerge.ClockInstant(AvailableNs);
 public bool NativeContinuationPerformed=>false;
 public bool NativeAcknowledgementClaimed=>false;
 public bool FinancialAuthoritySupplied=>false;
 public EmulatorQuote BindQuote(long actualRecoveryObservationSequence)
 {
  if(actualRecoveryObservationSequence<=LastAcknowledgedFrameSequence+1)throw new InvalidDataException("RECOVERY.SOURCE.NEW_FINANCIAL_OBSERVATION_SEQUENCE_REQUIRED");
  var provenance=string.Create(CultureInfo.InvariantCulture,$"backtesting/{Subject.RunId:N}/{Subject.ControlGeneration}/Databento/GLBX.MDP3/{PublisherId}/{InstrumentId}/financial-recovery-original-quote/{actualRecoveryObservationSequence}/raw/{OriginalQuoteOrdinal}/{OriginalSourceSha256}");
  return new(Subject.Contract,Bid,Ask,BidSize,AskSize,DateTime.UnixEpoch.AddTicks(EventNs/100),Subject.ControlGeneration,actualRecoveryObservationSequence,provenance);
 }
}
/// <summary>Pure declared quote-only input extraction. A trade's carried book is never a new quote; no native, strategy or financial effect runs here.</summary>
public static class FinancialRecoveryOriginalQuote
{
 static JsonDocument Json(WorkerPinnedFile pin,int max){WorkerV2Files.Verify(pin);return JsonDocument.Parse(WorkerV2Files.Read(pin.Path,max));}
 static WorkerPinnedFile Pin(string path){var bytes=WorkerV2Files.Read(path,33554432);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));}
 static long N(JsonElement value,string key)=>value.GetProperty(key).GetInt64();
 static void Need(bool yes){if(!yes)throw new InvalidDataException("RECOVERY.SOURCE.GENUINE_ORIGINAL_QUOTE_REQUIRED");}
 public static FinancialRecoveryQuote Read(WorkerPinnedFile envelopePin,WorkerPinnedFile startupPin,
  WorkerPinnedFile completedSource,WorkerPinnedFile drainedSource,WorkerPinnedFile failedSource,
  long acknowledgedRawOrdinal,long acknowledgedFrameSequence,long originalQuoteOrdinal)
 =>ReadCore(envelopePin,startupPin,completedSource,drainedSource,failedSource,acknowledgedRawOrdinal,acknowledgedFrameSequence,originalQuoteOrdinal,null);
 public static FinancialRecoveryQuote ReadPinnedProof(WorkerPinnedFile envelopePin,WorkerPinnedFile startupPin,WorkerPinnedFile proofPin)
 {
  using var json=Json(proofPin,1048576);var proof=json.RootElement.Deserialize<FinancialRecoverySourceProof>(WorkerV2Files.Json)??throw new InvalidDataException("RECOVERY.SOURCE.PROOF_REQUIRED");
  return ReadCore(envelopePin,startupPin,proof.CompletedSource,proof.OriginalFailure,proof.OriginalFailure,proof.AcknowledgedRawOrdinal,proof.AcknowledgedFrameSequence,proof.QuoteRawOrdinal,proof);
 }
 static FinancialRecoveryQuote ReadCore(WorkerPinnedFile envelopePin,WorkerPinnedFile startupPin,WorkerPinnedFile completedSource,WorkerPinnedFile drainedSource,WorkerPinnedFile failedSource,long acknowledgedRawOrdinal,long acknowledgedFrameSequence,long originalQuoteOrdinal,FinancialRecoverySourceProof? proof)
 {
  using var ej=Json(envelopePin,1048576);var e=ej.RootElement.Deserialize<FinancialOwnedInvocationEnvelope>(WorkerV2Files.Json)!;
  Need(e.Version==1&&e.Contract=="FinancialOwnedInvocation.v1"&&e.Subject.RunId!=Guid.Empty&&e.Subject.RunId==e.Worker.Subject.RunId&&e.Subject.ControlGeneration==e.Worker.Subject.Generation&&acknowledgedRawOrdinal>0&&acknowledgedFrameSequence>0&&originalQuoteOrdinal>acknowledgedRawOrdinal);
  foreach(var pin in new[]{startupPin,completedSource,drainedSource,failedSource})WorkerV2Files.Within(e.Worker.MutableDirectory,pin.Path);
  using var sj=Json(startupPin,33554432);var b=sj.RootElement.GetProperty("SourceBinding").Deserialize<NativeJournalBinding>(WorkerV2Files.Json)!;
  Need(b.RunId==e.Subject.RunId&&b.ControlGeneration==e.Subject.ControlGeneration&&b.WorkerGeneration==e.Subject.ClockGeneration&&b.JournalEpoch==e.Subject.SourceJournalEpoch&&b.Session.CommandStream==e.Subject.SourceSessionId&&b.Session.Contract==e.Subject.Contract);
  using var recipeJson=Json(e.NativeRecipe,1048576);var recipe=recipeJson.RootElement.Deserialize<FinancialProtectionNativeRecipe>(WorkerV2Files.Json)!;
  Need(recipe.Subject==e.Subject&&recipe.WorkerGeneration==b.WorkerGeneration&&recipe.NativeTradeEpoch==b.NativeTradeEpoch&&recipe.OriginalRawSource.Sha256==sj.RootElement.GetProperty("RawSourceSha256").GetString());
  using var ij=Json(recipe.RawSourceIndex,33554432);Need(ij.RootElement.GetProperty("SourceSha256").GetString()==recipe.OriginalRawSource.Sha256);
  var rows=ij.RootElement.GetProperty("Rows").EnumerateArray().ToArray();Need(originalQuoteOrdinal<=rows.Length&&rows.Length<=4096);
  var prior=rows.Single(x=>N(x,"OriginalRawOrdinal")==acknowledgedRawOrdinal);var pending=rows.Single(x=>N(x,"OriginalRawOrdinal")==acknowledgedRawOrdinal+1);var selected=rows.Single(x=>N(x,"OriginalRawOrdinal")==originalQuoteOrdinal);
  WorkerV2Files.Verify(recipe.OriginalRawSource);var raw=WorkerV2Files.Read(recipe.OriginalRawSource.Path,1048576);
  Need(raw.Length>=128&&raw[0]==68&&raw[1]==66&&raw[2]==78&&raw[3]==3&&BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4,4))+8==128&&(raw.Length-128)%368==0&&(raw.Length-128)/368==rows.Length);
  ReadOnlySpan<byte> Record(long ordinal)=>raw.AsSpan(checked(128+((int)ordinal-1)*368),368);
  foreach(var pair in new[]{(acknowledgedRawOrdinal,prior),(acknowledgedRawOrdinal+1,pending),(originalQuoteOrdinal,selected)}){var item=Record(pair.Item1);Need(item[0]*4==368&&item[1]==10&&Convert.ToHexStringLower(SHA256.HashData(item))==pair.Item2.GetProperty("OriginalRecordSha256").GetString()&&BinaryPrimitives.ReadInt64LittleEndian(item[8..])==N(pair.Item2,"EventNs")&&BinaryPrimitives.ReadInt64LittleEndian(item[32..])==N(pair.Item2,"ReceiveNs")&&N(pair.Item2,"AvailableNs")==Math.Max(N(pair.Item2,"EventNs"),N(pair.Item2,"ReceiveNs")));}
  var firstQuote=Enumerable.Range(checked((int)acknowledgedRawOrdinal+1),checked(rows.Length-(int)acknowledgedRawOrdinal)).First(n=>Record(n)[28]==(byte)'M'&&N(rows[n-1],"AvailableNs")>=N(pending,"AvailableNs"));Need(originalQuoteOrdinal==firstQuote);
  // The first eligible original M follows genuine trades; carried trade books are never promoted.
  for(var ordinal=acknowledgedRawOrdinal+1;ordinal<originalQuoteOrdinal;ordinal++)Need(Record(ordinal)[28]==(byte)'T');
  var record=Record(originalQuoteOrdinal);Need(record[28]==(byte)'M'&&BinaryPrimitives.ReadUInt16LittleEndian(record[2..])==b.Publisher&&BinaryPrimitives.ReadUInt32LittleEndian(record[4..])==b.Instrument);
  using var cj=Json(completedSource,8388608);var completed=cj.RootElement;var frame=completed.GetProperty("ActualFrameId").GetGuid();var ack=completed.GetProperty("ActualNativeAcknowledgement");
  Need(completed.GetProperty("Version").GetInt32()==3&&frame==PretradeSourceProgressRules.FrameId(e.Subject.RunId,e.Subject.ControlGeneration,acknowledgedFrameSequence)&&N(completed,"OriginalRawOrdinal")==acknowledgedRawOrdinal&&completed.GetProperty("InputAcknowledgementObserved").GetBoolean()&&completed.GetProperty("OriginalFrameLeaseReleased").GetBoolean()&&N(ack,"OriginalRawOrdinal")==acknowledgedRawOrdinal&&N(ack,"AvailableNs")==N(prior,"AvailableNs")&&ack.GetProperty("ActualSourceReplayFrameId").GetGuid()==frame);
  Need(Path.GetFullPath(completedSource.Path)==Path.GetFullPath(Path.Combine(e.Worker.MutableDirectory,"aggregate-publications","actual-completed-source-frame-"+frame.ToString("N")+".json")));
  if(proof is null){
  using var dj=Json(drainedSource,16777216);var drained=dj.RootElement;RequireFinancialDrainedEvidence(drained);Need(drained.GetProperty("ActualFrameId").GetGuid()==frame&&N(drained,"OriginalRawOrdinal")==acknowledgedRawOrdinal&&N(drained,"OriginalClockNanoseconds")==N(prior,"AvailableNs")&&drained.GetProperty("NativeTradeEpoch").GetGuid()==b.NativeTradeEpoch&&drained.GetProperty("JournalEpoch").GetGuid()==b.JournalEpoch);
  Need(Path.GetFullPath(drainedSource.Path)==Path.GetFullPath(Path.Combine(e.Worker.MutableDirectory,"aggregate-publications","actual-drained-source-frame-"+frame.ToString("N")+".json")));
  using var fj=Json(failedSource,8388608);Need(fj.RootElement.GetProperty("ActualFrameId").GetGuid()==PretradeSourceProgressRules.FrameId(e.Subject.RunId,e.Subject.ControlGeneration,acknowledgedFrameSequence+1)&&fj.RootElement.GetProperty("BoundedFailure").GetString()!.Contains("SynchronizeClockBeforeInstantAsync",StringComparison.Ordinal));
  }else{
   Need(proof.Contract=="IM.RetainedOriginalQuoteSourceProof.v1"&&proof.OriginalRunId==e.Subject.RunId&&proof.ControlGeneration==e.Subject.ControlGeneration&&proof.OriginalSourceSha256==recipe.OriginalRawSource.Sha256&&proof.QuoteRecordSha256==selected.GetProperty("OriginalRecordSha256").GetString()&&proof.RecoveryObservationSequence>acknowledgedFrameSequence+1);
   using var fj=Json(proof.OriginalFailure,8388608);Need(fj.RootElement.GetProperty("Subject").GetProperty("RunId").GetGuid()==e.Subject.RunId&&fj.RootElement.GetProperty("Reason").GetString()!.Contains("FinancialPreparedWaveEntryProducer",StringComparison.Ordinal));
   Need(ReplayInputMerge.ClockInstant(N(selected,"AvailableNs")).UtcDateTime<=proof.ClosingValidUntilUtc);
  }
  using var mj=Json(e.Worker.Clock,1048576);var mapping=mj.RootElement.Deserialize<EsDailyClockMapping>(EsDailySnapshotJson.CreateOptions())!;new SnapshotScenarioClock(mapping).RequireFinancialIdentity();
  var eventNs=N(selected,"EventNs");var receiveNs=N(selected,"ReceiveNs");var available=N(selected,"AvailableNs");Need(eventNs>0&&receiveNs>0&&available>=N(pending,"AvailableNs")&&N(pending,"AvailableNs")>=N(prior,"AvailableNs"));
  var bidRaw=BinaryPrimitives.ReadInt64LittleEndian(record[48..]);var askRaw=BinaryPrimitives.ReadInt64LittleEndian(record[56..]);var bidSize=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(record[64..]));var askSize=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(record[68..]));Need(bidRaw>0&&askRaw>=bidRaw&&bidSize>0&&askSize>0);
  var evidence=proof is null?new[]{envelopePin,startupPin,completedSource,drainedSource,failedSource,e.NativeRecipe,recipe.OriginalRawSource,recipe.RawSourceIndex,e.Worker.Clock,Pin(Path.Combine(e.Worker.MutableDirectory,"selected-fill-atr-publication.json"))}:new[]{envelopePin,startupPin,completedSource,proof.OriginalFailure,e.NativeRecipe,recipe.OriginalRawSource,recipe.RawSourceIndex,e.Worker.Clock};
  return new(e.Subject,originalQuoteOrdinal,eventNs,receiveNs,available,bidRaw/1000000000m,askRaw/1000000000m,bidSize,askSize,BinaryPrimitives.ReadUInt32LittleEndian(record[44..]),b.Publisher,b.Instrument,acknowledgedRawOrdinal,acknowledgedFrameSequence,N(prior,"AvailableNs"),N(pending,"AvailableNs"),b.NativeTradeEpoch,b.JournalEpoch,recipe.OriginalRawSource.Sha256,evidence);
 }
 /// <summary>Version check only: caller still verifies pinned frame/source and real ACK/released lease.</summary>
 public static void RequireFinancialDrainedEvidence(JsonElement drained)
 {
  var contract=drained.GetProperty("Contract").GetString();
  if(contract=="FinancialNativeSourceFrameDrained.v2")Need(drained.GetProperty("ActualRootAndAuditDrained").GetBoolean());
  else if(contract=="FinancialNativeSourceFrameDrained.v3")
   Need(drained.GetProperty("ActualFinancialFrameJoined").GetBoolean()&&!drained.GetProperty("StrategyAuditDrained").GetBoolean()&&
    drained.GetProperty("StrategyAuditBoundary").GetString()=="ApprovedEntry.BeforeNextGroup.FinalObservationAndStop"&&!drained.TryGetProperty("ActualRootAndAuditDrained",out _));
  else Need(false);
  Need(!drained.GetProperty("InputAcknowledgementObserved").GetBoolean()&&!drained.GetProperty("FinancialReadinessInferred").GetBoolean());
 }
}
