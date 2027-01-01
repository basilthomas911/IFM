using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed record PreparedNormalDiagnostic(long Sequence,string Category,string Level,int EventId,string Message,string? ExceptionType,string? ExceptionMessage,string? ExceptionStack);
public sealed record PreparedNormalDiagnosticSnapshot(long Seen,long Dropped,int RetainedBytes,PreparedNormalDiagnostic? FirstFault,PreparedNormalDiagnostic[] Records);
/// <summary>Bounded original normal logging evidence only. No console I/O, retry or business action.</summary>
public sealed class PreparedRootDiagnostics(ILogger original):ILoggerProvider,ILogger
{
 const int MaximumRecords=64,MaximumBytes=262144;readonly object sync=new();readonly List<PreparedNormalDiagnostic> records=[];long seen,dropped;int bytes;PreparedNormalDiagnostic? firstFault;
 public ILogger CreateLogger(string categoryName)=>new Category(this,categoryName);
 public IDisposable? BeginScope<TState>(TState state)where TState:notnull=>null;
 public bool IsEnabled(LogLevel level)=>level>=LogLevel.Warning;
 static string Text(string value,int maximum)
 {
  value=Regex.Replace(value,@"(?i)(password|pwd|secret|token)\s*=\s*[^;\s]+","$1=[Redacted]");
  value=Regex.Replace(value,@"(?i)(postgres(?:ql)?://[^:/\s]+:)[^@\s]+@","$1[Redacted]@");return value.Length<=maximum?value:value[..maximum];
 }
 void Record<TState>(string category,LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)
 {
  if(!IsEnabled(level))return;string message;try{message=formatter(state,error);}catch(Exception e){message="LoggerFormatterFailed:"+e.GetType().Name;}
  lock(sync)
  {
   var row=new PreparedNormalDiagnostic(++seen,Text(category,128),level.ToString(),id.Id,Text(message,1024),error?.GetType().FullName,error is null?null:Text(error.Message,1024),error is null?null:Text(error.StackTrace??"",4096));
   if(error is not null&&firstFault is null)firstFault=row;
   var size=Encoding.UTF8.GetByteCount(System.Text.Json.JsonSerializer.Serialize(row));if(records.Count>=MaximumRecords||size>MaximumBytes-bytes){dropped++;return;}records.Add(row);bytes+=size;
  }
 }
 public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)
 {Record("ExplicitNormalRoot",level,id,state,error,formatter);original.Log(level,id,state,error,formatter);}
 public PreparedNormalDiagnosticSnapshot Capture(){lock(sync)return new(seen,dropped,bytes,firstFault,records.ToArray());}
 public void Dispose(){}
 sealed class Category(PreparedRootDiagnostics owner,string category):ILogger
 {public IDisposable? BeginScope<TState>(TState state)where TState:notnull=>null;public bool IsEnabled(LogLevel level)=>owner.IsEnabled(level);public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)=>owner.Record(category,level,id,state,error,formatter);}
}
