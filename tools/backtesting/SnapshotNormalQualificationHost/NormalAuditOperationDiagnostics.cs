using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
namespace Ifm.SnapshotNormalQualification;
public sealed record NormalAuditFault(int Sequence,string Operation,string ExceptionType,string Message,string? SqlState,string? StackTrace);
public sealed record NormalAuditDiagnosticSnapshot(ImmutableArray<NormalAuditFault> Faults,int Overflow,string? LastAppendDisposition,Guid? LastAppendEvent);
/// <summary>Tool-only bounded physical cause retention, before a supervisor can cancel its caller. Never changes outcomes/retries.</summary>
public sealed class NormalAuditOperationDiagnostics
{
 readonly object gate=new();readonly List<NormalAuditFault> faults=[];int overflow;string? append;Guid? eventId;
 static string Safe(string? text,int maximum){var bounded=(text??"")[..Math.Min(text?.Length??0,maximum)];var redacted=Regex.Replace(bounded,@"(?i)(password|pwd|secret|token)\s*[=:]\s*[^;\s]+","$1=<redacted>");return redacted[..Math.Min(redacted.Length,maximum)];}
 public void Record(string operation,Exception error)
 {
  var actual=error.GetBaseException();lock(gate){if(faults.Count==16){overflow++;return;}faults.Add(new(faults.Count+1,Safe(operation,128),actual.GetType().FullName??actual.GetType().Name,Safe(actual.Message,2048),actual is Npgsql.PostgresException pg?pg.SqlState:null,Safe(actual.StackTrace,4096)));}
 }
 public void Appended(Guid id,EsDailyAuditAppendReceipt receipt){lock(gate){eventId=id;append=$"Committed={receipt.Committed};DeliveryAttempted={receipt.DeliveryAttempted};Category={Safe(receipt.FailureCategory,128)};Explanation={Safe(receipt.Explanation,2048)}";}}
 public NormalAuditDiagnosticSnapshot Snapshot(){lock(gate)return new(faults.ToImmutableArray(),overflow,append,eventId);}
 public ILogger Logger(string category)=>new DiagnosticLogger(this,category);
 sealed class DiagnosticLogger(NormalAuditOperationDiagnostics owner,string category):ILogger
 {public IDisposable? BeginScope<TState>(TState state)where TState:notnull=>null;public bool IsEnabled(LogLevel level)=>level>=LogLevel.Warning;
  public void Log<TState>(LogLevel level,EventId id,TState state,Exception? exception,Func<TState,Exception?,string> formatter){if(IsEnabled(level)&&exception is not null)owner.Record("Logger."+category+"/"+id.Id,exception);}}
}
public sealed class NormalAuditDiagnosticPostgres(IPostgresEventTransaction actual,NormalAuditOperationDiagnostics diagnostics):IPostgresEventTransaction
{
 async Task<T> Run<T>(string name,Func<Task<T>> call){try{return await call().ConfigureAwait(false);}catch(Exception error){diagnostics.Record(name,error);throw;}}
 public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>Run("Postgres.Execute",()=>actual.ExecuteAsync(operation,token));
 public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>Run("Postgres.ExecuteOnce",()=>actual.ExecuteOnceAsync(operation,token));
 public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>Run("Postgres.ReadOnly",()=>actual.ExecuteReadOnlySnapshotAsync(operation,token));
}
