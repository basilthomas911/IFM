using System.Reflection;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static void ConfigureNatsAudit()
 {
  var p=invocation.NatsAuditProfile??throw new InvalidDataException("RAM.NATS.ACTUAL_SOCKET_PROFILE_REQUIRED");
  if(!p.Principal.Contains(invocation.RunId.ToString("N"),StringComparison.Ordinal)||string.IsNullOrWhiteSpace(p.Account)||
   !p.InboxPrefix.StartsWith("_INBOX.",StringComparison.Ordinal)||!p.InboxPrefix.Contains(invocation.RunId.ToString("N"),StringComparison.Ordinal))
   throw new InvalidDataException("RAM.NATS.ACTUAL_RUN_SOCKET_IDENTITY_REQUIRED");
  var type=Type.GetType("TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsAuditSocketProfile, TomasAI.IFM.Framework.Messaging.Nats",false)
   ??throw new InvalidDataException("RAM.NATS.QUALIFIED_MESSAGING_OVERLAY_REQUIRED");
  var endpoint=p.Endpoint??(invocation.Mode is "stonex-monitor" or "stonex-reentry"?BacktestingNatsOptions.IsolatedQualificationUrl:BacktestingNatsOptions.DedicatedUrl);
  BacktestingNatsOptions.RequireDedicatedUrl(endpoint);
  var setup=Read<BacktestingPreparedFinancialHostSetup>(invocation.FinancialSetup);
  if(!setup.ConfigurationTemplates.TryGetValue("IFM_TEST_NATS_URL",out var selected)||selected!=endpoint)
   throw new InvalidDataException("RAM.NATS.PINNED_DESTINATION_MISMATCH");
  var method=type.GetMethod(endpoint==BacktestingNatsOptions.IsolatedQualificationUrl?"ConfigureIsolatedQualification":"Configure",BindingFlags.Public|BindingFlags.Static,null,[typeof(string),typeof(string),typeof(string),typeof(string)],null)
   ??throw new InvalidDataException("RAM.NATS.SOCKET_CONFIGURATION_CONTRACT_REQUIRED");
  try{method.Invoke(null,[p.ServerId,p.Principal,p.Account,p.InboxPrefix]);}
  catch(TargetInvocationException error)when(error.InnerException is not null){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();throw;}
 }
}
