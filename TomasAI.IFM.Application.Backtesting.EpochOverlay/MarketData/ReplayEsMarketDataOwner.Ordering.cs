using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.MarketData;
public sealed partial class ReplayEsMarketDataOwner
{
 /// <summary>Same-instant acknowledgement through the existing native owner. No source, business root or quote is invented.</summary>
 public async Task ObserveOrderingClockHandshakeAsync(CancellationToken token)
 {
  var ordering=clock.Ordering??throw new InvalidOperationException("ORDER.BINDING_REQUIRED");
  await barrier.WaitForQuiescenceAsync(token);
  if(native.Generation!=clock.WorkerGenerationId)throw new InvalidOperationException("ORDER.NATIVE_GENERATION_MISMATCH");
  if(WorkerEpochProtocolScope.Current is{} protocol)await protocol.RequireAsync(WorkerEpochEffect.Startup,token);
  var instant=clock.GetUtcNow();native.AdvanceClock(instant);ordering.ObserveNativeAdvance(native,instant);
 }
}
