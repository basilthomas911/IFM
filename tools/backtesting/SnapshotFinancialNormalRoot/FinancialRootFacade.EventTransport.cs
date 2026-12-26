namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 public Ifm.SnapshotNormalEventTransport.NormalEventTransportEvidence? ReadActualNormalEventTransport()=>normalEventTransport?.Inspect();
 internal async Task StopJoinedFailedPretradeEventTransportAsync(CancellationToken token)
 {if(normalEventTransport is not null)await normalEventTransport.StopOwnedFailedPretradeAsync(token).ConfigureAwait(false);}
 public async Task StopJoinedNormalEventTransportAsync(CancellationToken token)
 {if(normalEventTransport is not null)await normalEventTransport.StopAsync(token).ConfigureAwait(false);}
}
