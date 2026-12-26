using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed record PreparedActualSetupDiagnostics(PreparedNormalDiagnosticSnapshot Log,bool DeploymentReadAttempted,bool DeploymentReadSucceeded,EsDailyDeploymentDefinition? ActualCommittedDeployment,string? Unavailable){public Ifm.SnapshotNormalEventTransport.NormalEventTransportEvidence? NormalEventTransport{get;init;}public PreparedResolvedService[] ResolvedServices{get;init;}=[];};
public sealed partial class PreparedHistoryRootFacade
{
 public Ifm.SnapshotNormalEventTransport.NormalEventTransportEvidence? ReadActualNormalEventTransport()=>normalEvents?.Inspect();
 public PreparedNormalDiagnosticSnapshot ReadActualNormalDiagnostics()=>((PreparedRootDiagnostics)logger).Capture();
 /// <summary>Normal readonly source state under the same original cleanup budget, before shutdown.
 /// Failure to read stays unavailable; no retry, resume command, projection or activation is issued.</summary>
 public async Task<PreparedActualSetupDiagnostics> ReadActualSetupDiagnosticsAsync(CancellationToken token)
 {
  var log=ReadActualNormalDiagnostics();if(requestedDeployment is not{} id)return new(log,false,false,null,"DeploymentNotRequested"){NormalEventTransport=normalEvents?.Inspect(),ResolvedServices=ReadActualServiceResolution()};
  try
  {
   if(owner.Identity.RunId!=admission.RunId||owner.Identity.Generation!=admission.ControlGeneration)throw new InvalidDataException("PREPARED.DIAGNOSTICS.ORIGINAL_OWNER_CHANGED");
   var source=provider.GetRequiredService<IEventSourceActorDbContext>();var db=provider.GetRequiredService<IDbContextFactory>();var store=new EsDailyDeploymentStore(source,db);
   var value=await owner.RunCleanupAsync(ct=>store.ReadAsync(id,ct),token).ConfigureAwait(false);return new(ReadActualNormalDiagnostics(),true,true,value,null){NormalEventTransport=normalEvents?.Inspect(),ResolvedServices=ReadActualServiceResolution()};
  }
  catch(Exception error){return new(ReadActualNormalDiagnostics(),true,false,null,error.GetType().Name+":"+error.Message[..Math.Min(error.Message.Length,512)]){NormalEventTransport=normalEvents?.Inspect(),ResolvedServices=ReadActualServiceResolution()};}
 }
}
