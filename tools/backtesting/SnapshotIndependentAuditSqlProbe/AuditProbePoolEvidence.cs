using System.Reflection;
using System.Globalization;
using Npgsql;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public static class AuditProbePoolEvidence
{
 static SortedDictionary<string,string> Values(string text,bool redact)
 {var b=new NpgsqlConnectionStringBuilder(text);var v=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);foreach(string k in b.Keys){var secret=k.Contains("password",StringComparison.OrdinalIgnoreCase)||k.Equals("Username",StringComparison.OrdinalIgnoreCase)||k.Contains("passfile",StringComparison.OrdinalIgnoreCase);v[k]=redact&&secret?"[REDACTED]":Convert.ToString(b[k],CultureInfo.InvariantCulture)??"";}return v;}
 public static void Write(string path,PostgresEventTransaction raw,EventSourceActorDbContext source)
 {
  const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
  var transaction=(string)raw.GetType().GetField("connectionString",flags)!.GetValue(raw)!;var lazy=source.GetType().GetField("_eventLogAppender",flags)!.GetValue(source)!;var appender=lazy.GetType().GetProperty("Value")!.GetValue(lazy)!;var append=(string)appender.GetType().GetField("_connectionString",flags)!.GetValue(appender)!;
  var ordinary=source.ConnectionString;bool Same(string a,string b)=>Values(a,false).SequenceEqual(Values(b,false));var equal=Same(transaction,ordinary)&&Same(transaction,append);
  WorkerV2Files.WriteImmutable(path,new{Contract="F3.AuditPoolIdentity.v1",EqualAcrossTransactionSchemaAndActualAppender=equal,Transaction=Values(transaction,true),SchemaProvider=Values(ordinary,true),ActualSelectedAppender=Values(append,true),AppenderType=appender.GetType().FullName});
  if(!equal)throw new InvalidDataException("AUDIT.PROBE.ACTUAL_POOL_IDENTITIES_DIFFER");
 }
}
