using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Input-only edits. Never supplies missing strategy evidence or changes a strategy rule.</summary>
public static class BacktestingPreparedEditorBindings
{
 public static BacktestingPreparedSessionPayload Apply(BacktestingPreparedSessionPayload payload,BacktestingPreparedRangeDefinition definition)
 {
  var bindings=payload.StrategyBindings.Select(b=>
  {
   var setting=definition.Strategies.Single(s=>s.Strategy==b.Strategy);
   var start=BacktestingPreparedConfigurationValidation.WindowNs(payload.SessionDate,setting.Window.StartInclusive,setting.Window.TimeZone);
   var end=BacktestingPreparedConfigurationValidation.WindowNs(payload.SessionDate,setting.Window.EndExclusive,setting.Window.TimeZone);
   var qualifiedStart=b.PreparedWindowStartNs??b.WindowStartNs;var qualifiedEnd=b.PreparedWindowEndNs??b.WindowEndNs;
   BacktestingPreparedConfigurationValidation.Require(start>=qualifiedStart&&end<=qualifiedEnd,"WINDOW_OUTSIDE_PREPARED_COVERAGE");
   return start==b.WindowStartNs&&end==b.WindowEndNs?b:b with{WindowStartNs=start,WindowEndNs=end,PreparedWindowStartNs=qualifiedStart,PreparedWindowEndNs=qualifiedEnd};
  }).ToImmutableArray();
  var templates=payload.StrategyTemplates.Select(t=>
  {
   var enabled=definition.Strategies.Single(s=>s.Strategy==t.Strategy).Enabled;
   if(t.Configuration.Status!=EsDailyFieldStatus.Present||t.Configuration.Value is not{} configuration||configuration.Enabled.Status!=EsDailyFieldStatus.Present||configuration.Enabled.Value is null)
   {BacktestingPreparedConfigurationValidation.Require(enabled,"ENABLED_EDIT_REQUIRES_CAPTURED_CONFIGURATION");return t;}
   if(configuration.Enabled.Value.Value==enabled)return t;
   var reason="Explicit prepared configuration "+definition.ProfileId.ToString("D")+" revision "+definition.Revision+" enabled setting.";
   return t with{Configuration=t.Configuration with{SourceReceipt=null,Reason=reason,Value=configuration with{Enabled=configuration.Enabled with{Value=new EsDailyFlag(enabled),SourceReceipt=null,Reason=reason}}}};
  }).ToImmutableArray();
  return payload with{StrategyBindings=bindings,StrategyTemplates=templates};
 }
}
