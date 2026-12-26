using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Same trusted host opening preparation as ReplayWorkerRun. No worker business permission is granted.</summary>
public static class FinancialRootWorkflowStartup
{
 public static void InstallConfiguration(ConfigurationManager configuration,string originalOwnedAccount)
 {
  ArgumentException.ThrowIfNullOrWhiteSpace(originalOwnedAccount);
  configuration["AppSettings:IntrinsicTimeStrategyWorkflow:Enabled"]="true";
  const string portfolio="AppSettings:IntrinsicTimeStrategyWorkflow:DevelopmentPortfolio:";
  configuration[portfolio+"Enabled"]="true";
  configuration[portfolio+"ExecutionAccountReference"]=originalOwnedAccount;
 }
 public static void Bind(IntrinsicTimeStrategyWorkflowOptions options,TimeProvider originalClock,ITradeBroker originalBroker)
 {
  ArgumentNullException.ThrowIfNull(options);
  if(!options.Enabled||!options.EsDailyOnly||options.LocalDecisionRuntimeEnabled||options.ExecuteDevelopmentOpenings)
   throw new InvalidOperationException("FINANCIAL.ROOT.EXPLICIT_ES_DAILY_WORKFLOW_CONFIGURATION_REQUIRED");
  options.AuthorizeBacktestingOpenings(originalClock,originalBroker);
 }
}

