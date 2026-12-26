using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed partial class PreparedHistoryRootFacade
{
 /// <summary>Actual independent owning preparation projection, not caller-authored Ready or a provider escape.</summary>
 public async Task<EsDailyAuthorizedSnapshotProjection?> ExportAssignedSnapshotInputsAsync(string contract,DateOnly date,long knowledgeCutNs,CancellationToken token)
 {
  Require();var imported=actualImport??throw new InvalidOperationException("PREPARED.ROOT.ACTUAL_ASSIGNED_IMPORT_REQUIRED");
  if(actors?.IsReady!=true||startup is not{IsCompletedSuccessfully:true}||imported.FinancialReady||imported.RunId!=admission.RunId||imported.ControlGeneration!=admission.ControlGeneration||imported.ActualAssignedDeployment.Request.SessionId.Date!=date||imported.ActualAssignedDeployment.Request.SessionId.Contract!=contract||knowledgeCutNs<=0||knowledgeCutNs>checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100))
   throw new InvalidDataException("PREPARED.ROOT.EXACT_CAUSAL_ASSIGNED_EXPORT_REQUIRED");
  await owner.RunIoAsync(async ct=>{await provider.GetRequiredService<EsDailySnapshotPreparationOwner>().RefreshAsync(contract,date,ct).ConfigureAwait(false);return true;},token).ConfigureAwait(false);
  Require();return provider.GetRequiredService<EsDailySnapshotPreparationMemory>().Read(contract,date,knowledgeCutNs);
 }
}
