using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
public sealed record PresentationRootLog(long Sequence,string Category,string Level,int EventId,string Message,string? ExceptionType,string? ExceptionMessage,string? ExceptionStack);
public sealed record PresentationRootLogSnapshot(long Seen,long Dropped,int RetainedBytes,PresentationRootLog? FirstFault,PresentationRootLog[] Records);
public sealed record PresentationActorStartupState(string Mailbox,string ActualType,bool IsRunning);
public sealed record PresentationRootStartupEvidence(string Contract,string? ActualStartupTaskStatus,bool SupervisorResolved,bool SupervisorReady,PresentationActorStartupState[] ActualChildren,PresentationRootLogSnapshot ActualLogs);
/// <summary>Finite readonly original lifecycle evidence. It cannot start, retry or mark an actor Ready.</summary>
internal sealed class PresentationRootDiagnostics(ILogger original):ILoggerProvider,ILogger
{
 internal const int MaximumRecords=128,MaximumBytes=262144;readonly object gate=new();readonly List<PresentationRootLog> records=[];
 long seen,dropped;int bytes;PresentationRootLog? firstFault;
 public ILogger CreateLogger(string categoryName)=>new Category(this,categoryName);
 public IDisposable? BeginScope<TState>(TState state)where TState:notnull=>null;
 public bool IsEnabled(LogLevel level)=>level>=LogLevel.Information;
 static string Text(string value,int maximum)
 {
  value=Regex.Replace(value,"(?i)(password|pwd|secret|token|userid)([\"']?\\s*[:=]\\s*[\"']?)[^;\\s,\"']+","$1$2[Redacted]");
  value=Regex.Replace(value,@"(?i)(postgres(?:ql)?://[^:/\s]+:)[^@\s]+@","$1[Redacted]@");return value.Length<=maximum?value:value[..maximum];
 }
 void Record<TState>(string category,LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)
 {
  if(!IsEnabled(level))return;string message;try{message=formatter(state,error);}catch(Exception e){message="LoggerFormatterFailed:"+e.GetType().Name;}
  lock(gate)
  {
   var row=new PresentationRootLog(++seen,Text(category,128),level.ToString(),id.Id,Text(message,1024),error?.GetType().FullName,error is null?null:Text(error.Message,1024),error is null?null:Text(error.StackTrace??"",4096));
   if(error is not null&&firstFault is null)firstFault=row;
   var size=Encoding.UTF8.GetByteCount(System.Text.Json.JsonSerializer.Serialize(row));if(records.Count>=MaximumRecords||size>MaximumBytes-bytes){dropped++;return;}records.Add(row);bytes+=size;
  }
 }
 public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)
 {Record("ExplicitPresentationRoot",level,id,state,error,formatter);original.Log(level,id,state,error,formatter);}
 internal void RecordActualFailure(string operation,Exception error)=>Record(operation,LogLevel.Error,new EventId(1),operation,error,static (message,_)=>message);
 public PresentationRootLogSnapshot Capture(){lock(gate)return new(seen,dropped,bytes,firstFault,records.ToArray());}
 public void Dispose(){}
 sealed class Category(PresentationRootDiagnostics owner,string category):ILogger
 {public IDisposable? BeginScope<TState>(TState state)where TState:notnull=>null;public bool IsEnabled(LogLevel level)=>owner.IsEnabled(level);public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)=>owner.Record(category,level,id,state,error,formatter);}
}
