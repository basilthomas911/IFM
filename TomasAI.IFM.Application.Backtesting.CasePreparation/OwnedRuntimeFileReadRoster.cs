using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
namespace TomasAI.IFM.Application.Backtesting.CasePreparation;

/// <summary>Known generated owners. This is not permission to read arbitrary mutable output or a previous run.</summary>
public static class OwnedRuntimeFileReadRoster
{
 public static IReadOnlyList<string> ExactNames {get;}=Array.AsReadOnly(new[]{
  ".ifm-backtesting-owner.json","target.json","normal-invocation.json",
  "emulator-ledger.json","emulator-ledger.json.owner","normal-readiness.json","normal-completion.json","worker-execution.json","worker-failure.json","status.json",
  "startup-timer-dispatch.json","startup-causal-receipt-usage.json","session-plan-preflight.json","history-reuse.json","fresh-trading-state.json",
  "resolved-financial-input.json","observer-capability.txt","readiness-evidence.json","startup-only-qualification.json","single-actor-original-evidence.json",
  "lifecycle-entry-original.json","execution-monitor-work.json","financial-authority-maintenance.json","replay-intake-timings.json",
  "subscription-reconciliation-original.json","required-projection-reconciliation-original.json","completion-evidence.json",
  "market-data-process.json","market-data-process-xcbf.json","ordering-clock-evidence.json","ordering-final-evidence.json"});
 public static IReadOnlyList<string> GeneratedDirectories {get;}=Array.AsReadOnly(new[]{
  "emulator-ledger.json.checkpoints","es-native-inputs","readonly-results","readonly-charts"});
 public static void Append(ICollection<CaseAccessRule> rules,RuntimeBindingTargets targets)
 {
  foreach(var name in ExactNames)rules.Add(new("owned-file","Read",Path.Combine(targets.MutableDirectory,name)));
  rules.Add(new("owned-file","Read",Path.Combine(targets.MutableDirectory,targets.NamespaceKey+".json")));
  foreach(var name in GeneratedDirectories)rules.Add(new("owned-file","Read",Path.Combine(targets.MutableDirectory,name),true));
 }
}
