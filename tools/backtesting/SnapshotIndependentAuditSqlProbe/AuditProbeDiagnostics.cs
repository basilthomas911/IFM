using System.Text.Json;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using System.Text.RegularExpressions;
public static class AuditProbeDiagnostics
{
 public static object[] SafeExceptionChain(Exception error){var result=new List<object>();for(Exception? e=error;e is not null&&result.Count<8;e=e.InnerException)result.Add(new{Type=e.GetType().FullName,Message=SafeMessage(e.Message),SqlState=(e as Npgsql.PostgresException)?.SqlState});return result.ToArray();}
 public static EsDailyAuditSinkStatus SafeStatus(EsDailyAuditSinkStatus status)=>status with{Diagnostics=status.Diagnostics.Select(d=>d with{Explanation=SafeMessage(d.Explanation)!}).ToImmutableArray()};
 public static string? SafeMessage(string? message)
 {
  if(message is null)return null;
  var text=message;
  try{var key=Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY");if(key is not null){using var d=JsonDocument.Parse(key);if(d.RootElement.TryGetProperty("password",out var p)&&p.GetString() is{Length:>0} secret)text=text.Replace(secret,"[REDACTED]",StringComparison.Ordinal);}}catch(JsonException){}
  text=Regex.Replace(text,@"(?i)(password|pwd)\s*[:=]\s*[^;\s]+","$1=[REDACTED]");return text.Length>4096?text[..4096]:text;
 }
}
