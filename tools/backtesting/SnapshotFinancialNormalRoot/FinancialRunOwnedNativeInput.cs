using Ifm.SnapshotFinancialCausality;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Supplies the unchanged normal financial input dependency inside the original mutable run.
/// It does not start the intake, recover a prior strategy input, or grant entry authority.</summary>
internal static class FinancialRunOwnedNativeInput
{
 internal static string Install(IServiceCollection services,string originalMutableDirectory,
  SnapshotFinancialClock clock,AttemptSupervisor owner,FinancialCausalWorkRegistry causal)
 {
  causal.RequireOriginalOwner(clock,owner);
  if(!Path.IsPathFullyQualified(originalMutableDirectory))throw new InvalidDataException("FINANCIAL.INPUT.ORIGINAL_ABSOLUTE_MUTABLE_ROOT_REQUIRED");
  var root=Path.GetFullPath(originalMutableDirectory);
  var directory=Path.Combine(root,"financial","es-daily-native-inputs");
  WorkerV2Files.Within(root,directory);WorkerV2Files.RequireSafePath(directory);
  services.RemoveAll<EsDailyNativeInputQueue>();
  services.AddSingleton<EsDailyNativeInputQueue>(_=>
  {
   causal.RequireOriginalOwner(clock,owner);
   if(Directory.Exists(directory)||File.Exists(directory))throw new InvalidDataException("FINANCIAL.INPUT.FRESH_ORIGINAL_QUEUE_REQUIRED");
   return new EsDailyNativeInputQueue(directory,causal,clock,allowLiveRecovery:false);
  });
  return directory;
 }
}
