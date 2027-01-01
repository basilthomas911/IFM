using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
public sealed record EsDailyPresentationScope(string Namespace,string EvaluationScopeId,int TimeoutMilliseconds=2000)
{
 public void Validate(GetEsDailyPresentationQuery query)
 {
  if(string.IsNullOrWhiteSpace(Namespace)||string.IsNullOrWhiteSpace(EvaluationScopeId)||Namespace.Length>256||EvaluationScopeId.Length>256||TimeoutMilliseconds is <1 or >30000)throw new InvalidOperationException("Snapshot presentation source scope is unconfigured.");
  if(query.Kind==EsDailyPresentationKind.Capabilities)return;
  if(query.Namespace!=Namespace||query.EvaluationScopeId!=EvaluationScopeId)throw new ArgumentException("Snapshot presentation scope is unavailable.");
  if(query.Contract is not{Length:10}||!query.Contract.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(query.Contract[2..],"yyyyMMdd",out _)||query.ValueDate==default||query.Limit is <1 or >EsDailyPresentationContract.MaximumPage||query.AfterEvaluationId.Length>128||!Enum.IsDefined(query.Kind))throw new ArgumentException("Invalid bounded ES/Daily presentation request.");
  var from=Ns(query.FromEventNs);var through=Ns(query.ThroughEventNs);if(from.HasValue&&through.HasValue&&from>through)throw new ArgumentException("Invalid original event interval.");
  if(query.Kind is EsDailyPresentationKind.Evaluation or EsDailyPresentationKind.Snapshot)
   if(query.OriginalTriggerId==Guid.Empty||!Evaluation(query.EvaluationId))throw new ArgumentException("Exact original trigger and opaque evaluation identity required.");
  if(query.AfterEvaluationId.Length!=0&&!Evaluation(query.AfterEvaluationId))throw new ArgumentException("Invalid opaque presentation cursor.");
 }
 public static bool Evaluation(string value){const string prefix="esdaily.eval.v1:";return value.StartsWith(prefix,StringComparison.Ordinal)&&value.Length==prefix.Length+64&&value[prefix.Length..].All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');}
 public static long? Ns(string? value)=>value is null?null:long.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var ns)&&ns.ToString(CultureInfo.InvariantCulture)==value?ns:throw new ArgumentException("Original nanoseconds require exact Int64 text.");
}
