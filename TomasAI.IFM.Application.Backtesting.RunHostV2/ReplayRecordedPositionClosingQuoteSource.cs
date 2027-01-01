using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.Serialization;
namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Uses only the actually released replay book. Missing historical boundaries never trigger a live provider.</summary>
public sealed class ReplayRecordedPositionClosingQuoteSource(Func<ReplayFuturesApplicationServices?> market,TimeProvider clock,ReplayEsDataset dataset):IPositionClosingQuoteSource
{
 public Task<AcquiredPositionClosingQuote?> AcquireAsync(PositionClosingInstrument instrument,DateOnly date,DateTime boundaryUtc,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  if(instrument.IsOption||instrument.ContractId!=dataset.Contract||instrument.InstrumentId!=dataset.Instrument||instrument.Dataset!="GLBX.MDP3"
      ||date!=dataset.ValueDate||instrument.PublisherId!=0&&instrument.PublisherId!=dataset.Publisher)
      throw new ReplayNoCoverageException("RecordedPositionClosingQuoteIdentity");
  var owner=market();
  if(owner is null||!owner.TryGetLastTickPrice(instrument.ContractId,out var observed)||observed.Quote is not {} q)
      throw new ReplayNoCoverageException("RecordedPositionClosingQuoteRecovery");
  var now=clock.GetUtcNow();
  if(boundaryUtc.Kind!=DateTimeKind.Utc||boundaryUtc>now.UtcDateTime||q.EventTimestamp.UtcDateTime>boundaryUtc||q.ReceiveTimestamp>now
      ||q.ReceiveTimestamp<q.EventTimestamp||q.SourceSequence==0||q.BidPrice is not >0||q.AskPrice is not >0||q.BidPrice>q.AskPrice||q.BidSize<=0||q.AskSize<=0)
      throw new ReplayNoCoverageException("RecordedPositionClosingQuoteCausalBoundary");
  var record=JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.ReleasedReplayQuote.v1",dataset.Contract,dataset.Instrument,dataset.Publisher,dataset.ValueDate,AvailableAtUtc=now,Quote=q});
  var quote=new StoredPositionClosingQuote{ContractId=instrument.ContractId,InstrumentId=instrument.InstrumentId,ValueDate=date,
      EventTimestampNanoseconds=checked((q.EventTimestamp.UtcTicks-DateTime.UnixEpoch.Ticks)*100),ReceiveTimestampNanoseconds=checked((q.ReceiveTimestamp.UtcTicks-DateTime.UnixEpoch.Ticks)*100),
      SourceSequence=checked((uint)q.SourceSequence),HasBid=true,Bid=q.BidPrice!.Value,Ask=q.AskPrice!.Value,BidSize=checked((uint)q.BidSize),AskSize=checked((uint)q.AskSize),SourceArchiveSha256=Convert.ToHexString(SHA256.HashData(record))};
  return Task.FromResult<AcquiredPositionClosingQuote?>(FromReleased(instrument,date,boundaryUtc,now,quote,record));
 }
 public static AcquiredPositionClosingQuote FromReleased(PositionClosingInstrument instrument,DateOnly date,DateTime boundary,DateTimeOffset now,StoredPositionClosingQuote quote,byte[] record)
 {
  var available=checked((now.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
  if(instrument.IsOption||quote.ContractId!=instrument.ContractId||quote.InstrumentId!=instrument.InstrumentId||quote.ValueDate!=date||boundary.Kind!=DateTimeKind.Utc||boundary>now.UtcDateTime
   ||quote.EventTimestampNanoseconds>checked((boundary.Ticks-DateTime.UnixEpoch.Ticks)*100)||quote.ReceiveTimestampNanoseconds>available||quote.ReceiveTimestampNanoseconds<quote.EventTimestampNanoseconds
   ||quote.SourceSequence==0||!quote.HasBid||quote.Bid<=0||quote.Ask<=0||quote.Bid>quote.Ask||quote.BidSize==0||quote.AskSize==0||record.Length==0)
   throw new ReplayNoCoverageException("RecordedPositionClosingQuoteCausalBoundary");
  quote=quote with{EvidenceId="",SourceArchiveSha256=Convert.ToHexString(SHA256.HashData(record))};
  quote=quote with{EvidenceId=Convert.ToHexString(SHA256.HashData(MessagePackBinarySerializer.Shared.Serialize(quote)))};
  return new(quote,record.ToArray());
 }
}
