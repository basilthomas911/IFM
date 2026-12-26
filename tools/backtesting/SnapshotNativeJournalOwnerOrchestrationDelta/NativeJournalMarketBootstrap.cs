using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ifm.SnapshotNativeJournalRoot;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
namespace Ifm.SnapshotNativeJournalOwner;
public sealed record NativeJournalMarketBootstrapReceipt(string Schema,ulong OriginalRawOrdinal,long OriginalEventNs,long OriginalReceiveNs,long OriginalAvailableNs,string OriginalPublicationSha256,string OriginalPublicationEncoding,string OriginalPublicationBase64,ReplayNativeReadCut ActualReadCut,string Startup,string HistoryAndIndicators);
/// <summary>Starts the normal read-only API only after the real native publication has populated
/// its exact borrowed read view. No extra Apply, prefix omission, synthetic price or relaxed Start.</summary>
public sealed class NativeJournalMarketBootstrap(NativeJournalReadonlyApi api,ReplayMarketState actual,string contract,DateOnly date)
{
 public NativeJournalMarketBootstrapReceipt? Receipt{get;private set;}
 public async ValueTask StartAfterOriginalPublicationAsync(ReplayScheduledInput<ReplayMarketFrame> input,LivePublication publication,CancellationToken token)
 {
  if(Receipt is not null)return;
  token.ThrowIfCancellationRequested();
  if(input.Payload.Ordinal==0||input.Payload.EventNs!=input.EventNs||input.Payload.ReceiveNs!=input.ReceiveNs||input.Payload.AvailableNs!=input.AvailabilityNs||!actual.TryGetMarketPrice(contract,out var snapshot)||!actual.TryGetSessionStatistics(contract,out _))throw new InvalidDataException("NATIVE.JOURNAL.GENUINE_INITIAL_PUBLICATION_REQUIRED");
  // A real MBP10 Apply emits its quote before its trade. Quotes cannot create a normal
  // trade command; forward that original quote unchanged and wait for the same real
  // Apply's trade publication. Do not fabricate LastPrice to start the API earlier.
  if(snapshot.Trade is null&&publication.Source.Kind==1)return;
  // The normal API still checks real usable quote, age and session statistics. Any failure
  // propagates before assembler/normal producer/journal/native ACK for this original frame.
  await api.StartAsync(date,token).ConfigureAwait(false);
  var copy=publication;var bytes=MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref copy,1)).ToArray();
  if(bytes.Length!=656)throw new InvalidDataException("NATIVE.JOURNAL.PUBLICATION_ABI");
  Receipt=new("IFM.SP16.GenuineNativeMarketBootstrap.v1",input.Payload.Ordinal,input.EventNs,input.ReceiveNs,input.AvailabilityNs,Convert.ToHexStringLower(SHA256.HashData(bytes)),"NativeLivePublication.ManagedAbi656.v1",Convert.ToBase64String(bytes),actual.CaptureReadCut(),"ActualNormalRustMarketDataApi.StartAsyncAfterOriginalPublication","NotQualified.NoHistoryIndicatorsOrFinancialAuthority");
 }
}
