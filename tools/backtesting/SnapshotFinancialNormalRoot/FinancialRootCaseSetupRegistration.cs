using System.Text.Json;
using Ifm.SnapshotFinancialCaseSetup;
using Ifm.SnapshotFinancialOwnedInvocation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot;
public static class FinancialRootCaseSetupRegistration
{
 public static void Install(IServiceCollection services,Container injector,IHostEnvironment environment,FinancialOwnedInvocationEnvelope invocation,AttemptSupervisor owner,SnapshotFinancialClock clock,WorkerPinnedFile blueprintPin,Guid openingOperationId,Guid openingSourceId,Guid qualificationOperationId)
 {
  if(environment.EnvironmentName!="Backtesting"||services.Any(s=>s.ServiceType==typeof(IBacktestingOpeningCapitalAuthority)||s.ServiceType==typeof(FinancialRootCaseOpeningAuthority))||injector.GetCurrentRegistrations().Any(r=>r.ServiceType==typeof(IBacktestingOpeningCapitalAuthority)))throw new InvalidOperationException("FINANCIAL.SETUP.EXPLICIT_UNBOUND_BACKTESTING_REGISTRATION_REQUIRED");
  if(blueprintPin.Bytes is <1 or >1048576)throw new InvalidDataException("FINANCIAL.SETUP.BLUEPRINT_BYTE_BOUND");var bytes=WorkerV2Files.Read(blueprintPin.Path,1048576);if(bytes.LongLength!=blueprintPin.Bytes||WorkerV2Files.Hash(bytes)!=blueprintPin.Sha256)throw new InvalidDataException("FINANCIAL.SETUP.EXACT_BLUEPRINT_PIN_REQUIRED");WorkerV2Files.RejectDuplicateProperties(bytes);
  var blueprint=JsonSerializer.Deserialize<FinancialCaseSetupBlueprint>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.SETUP.BLUEPRINT_ABSENT");
  EsDailyLegacyRouteAdmission.Require(blueprint.Recipe.CapitalPolicyVersion,blueprint.Recipe.Limits.MaximumContracts);
  var value=new FinancialRootCaseOpeningAuthority(clock,owner,invocation.Subject,blueprint,openingOperationId,openingSourceId,qualificationOperationId);services.AddSingleton(value);services.AddSingleton<IBacktestingOpeningCapitalAuthority>(value);injector.RegisterInstance<IBacktestingOpeningCapitalAuthority>(value);
 }
}
