using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace TomasAI.IFM.Application.Api.Server.Core.AccessEffects;
public static class CoreFileEffects
{
 static T Run<T>(string p,string m,Func<T> f)=>NormalEffectAccess.Run("owned-file",p,m,f);
 static void Run(string p,string m,Action f)=>NormalEffectAccess.Run("owned-file",p,m,f);
 static Task RunAsync(string p,string m,Func<Task> f)=>NormalEffectAccess.RunAsync("owned-file",p,m,f);
 public static bool Exists(string? p)=>p is null?false:Run(p,"Read",()=>System.IO.File.Exists(p));
 public static FileAttributes GetAttributes(string p)=>Run(p,"Read",()=>System.IO.File.GetAttributes(p));
 public static string ReadAllText(string p)=>Run(p,"Read",()=>System.IO.File.ReadAllText(p));
 public static byte[] ReadAllBytes(string p)=>Run(p,"Read",()=>System.IO.File.ReadAllBytes(p));
 public static Task<string> ReadAllTextAsync(string p,CancellationToken ct=default)=>NormalEffectAccess.RunAsync("owned-file",p,"Read",()=>System.IO.File.ReadAllTextAsync(p,ct));
 public static FileStream OpenRead(string p)=>new CoreFileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read);
 public static void WriteAllText(string p,string? text)=>Run(p,"Write",()=>System.IO.File.WriteAllText(p,text));
 public static Task WriteAllTextAsync(string p,string? text,CancellationToken ct=default)=>RunAsync(p,"Write",()=>System.IO.File.WriteAllTextAsync(p,text,ct));
 public static Task WriteAllBytesAsync(string p,byte[] bytes,CancellationToken ct=default)=>RunAsync(p,"Write",()=>System.IO.File.WriteAllBytesAsync(p,bytes,ct));
 public static Task AppendAllTextAsync(string p,string? text,CancellationToken ct=default)=>RunAsync(p,"Write",()=>System.IO.File.AppendAllTextAsync(p,text,ct));
 public static Task WriteAllLinesAsync(string p,IEnumerable<string> text,CancellationToken ct=default)=>RunAsync(p,"Write",()=>System.IO.File.WriteAllLinesAsync(p,text,ct));
 public static void Move(string from,string to,bool overwrite=false)=>Run(from,"Write",()=>Run(to,"Write",()=>System.IO.File.Move(from,to,overwrite)));
 public static void Copy(string from,string to,bool overwrite=false)=>Run(from,"Read",()=>Run(to,"Write",()=>System.IO.File.Copy(from,to,overwrite)));
 public static void Delete(string p)=>Run(p,"Retire",()=>System.IO.File.Delete(p));
 public static async IAsyncEnumerable<string> ReadLinesAsync(string p,[EnumeratorCancellation]CancellationToken ct=default)
 {
  using var lease=NormalEffectAccess.Begin("owned-file",p,"Read");
  await foreach(var line in System.IO.File.ReadLinesAsync(p,ct)){lease?.Fence();yield return line;lease?.Fence();}lease?.Complete();
 }
}
public static class CoreDirectoryEffects
{
 public static DirectoryInfo CreateDirectory(string p)=>NormalEffectAccess.Run("owned-file",p,"Provision",()=>System.IO.Directory.CreateDirectory(p));
 public static bool Exists(string? p)=>p is null?false:NormalEffectAccess.Run("owned-file",p,"Read",()=>System.IO.Directory.Exists(p));
 public static string GetCurrentDirectory()=>System.IO.Directory.GetCurrentDirectory(); // Process context only; no filesystem access.
 public static string[] GetDirectories(string p)=>NormalEffectAccess.Run("owned-file",p,"Read",()=>System.IO.Directory.GetDirectories(p));
}
public sealed class CoreFileInfo(string path)
{public long Length=>NormalEffectAccess.Run("owned-file",path,"Read",()=>new System.IO.FileInfo(path).Length);}
public sealed class CoreFileStream:FileStream
{
 readonly string path;readonly string accessMode;readonly long appendStart=-1;
 static SafeFileHandle Open(string p,FileMode m,FileAccess a,FileShare s,int bufferSize,FileOptions options)
 {ArgumentException.ThrowIfNullOrEmpty(p);if(bufferSize<0)throw new ArgumentOutOfRangeException(nameof(bufferSize));SafeFileHandle? handle=null;try{using var lease=NormalEffectAccess.Begin("owned-file",p,a==FileAccess.Read?"Read":"Write");lease?.Fence();handle=File.OpenHandle(p,m,a,s,options);lease?.Complete();var result=handle;handle=null;return result;}finally{handle?.Dispose();}}
 public CoreFileStream(string p,FileMode m,FileAccess a,FileShare s,int bufferSize=4096,FileOptions options=FileOptions.None):base(Open(p,m,a,s,bufferSize,options),a,bufferSize,(options&FileOptions.Asynchronous)!=0){path=Path.GetFullPath(p);accessMode=a==FileAccess.Read?"Read":"Write";if(m==FileMode.Append){appendStart=NormalEffectAccess.Run("owned-file",path,"Read",()=>base.Length);NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Seek(0,SeekOrigin.End));}}
 public override string Name=>path;
 public override long Length=>NormalEffectAccess.Run("owned-file",path,"Read",()=>base.Length);
 public override long Position{get=>base.Position;set{if(value<0)throw new ArgumentOutOfRangeException(nameof(value));if(appendStart>=0&&value<appendStart)throw new IOException("Seeking before append origin is not permitted.");NormalEffectAccess.Run("owned-file",path,"Read",()=>base.Position=value);}}
 public override long Seek(long offset,SeekOrigin origin)=>NormalEffectAccess.Run("owned-file",path,"Read",()=>{var target=origin switch{SeekOrigin.Begin=>offset,SeekOrigin.Current=>base.Position+offset,SeekOrigin.End=>base.Length+offset,_=>throw new ArgumentException("Invalid origin.",nameof(origin))};if(appendStart>=0&&target<appendStart)throw new IOException("Seeking before append origin is not permitted.");return base.Seek(offset,origin);});
 public override Task CopyToAsync(Stream destination,int bufferSize,CancellationToken cancellationToken)=>NormalEffectAccess.RunAsync("owned-file",path,"Read",()=>base.CopyToAsync(destination,bufferSize,cancellationToken));
 protected override void Dispose(bool disposing){if(disposing)NormalEffectAccess.RunOwnedHandleCleanup(path,accessMode,()=>base.Dispose(true));else base.Dispose(false);}
 public override ValueTask DisposeAsync()=>NormalEffectAccess.RunOwnedHandleCleanupAsync(path,accessMode,()=>base.DisposeAsync());
 public override int Read(byte[] b,int o,int c)=>NormalEffectAccess.Run("owned-file",path,"Read",()=>base.Read(b,o,c));
 public override int Read(Span<byte> b){using var l=NormalEffectAccess.Begin("owned-file",path,"Read");var n=base.Read(b);l?.Complete();return n;}
 public override Task<int> ReadAsync(byte[] b,int o,int c,CancellationToken ct)=>NormalEffectAccess.RunAsync("owned-file",path,"Read",()=>base.ReadAsync(b,o,c,ct));
 public override ValueTask<int> ReadAsync(Memory<byte> b,CancellationToken ct=default)=>NormalEffectAccess.InvokeAsync("owned-file",path,"Read",()=>base.ReadAsync(b,ct));
 public override void Write(byte[] b,int o,int c)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Write(b,o,c));
 public override void Write(ReadOnlySpan<byte> b){using var l=NormalEffectAccess.Begin("owned-file",path,"Write");base.Write(b);l?.Complete();}
 public override Task WriteAsync(byte[] b,int o,int c,CancellationToken ct)=>NormalEffectAccess.RunAsync("owned-file",path,"Write",()=>base.WriteAsync(b,o,c,ct));
 public override ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken ct=default)=>NormalEffectAccess.InvokeAsync("owned-file",path,"Write",()=>base.WriteAsync(b,ct));
 public override void SetLength(long value){if(value<0)throw new ArgumentOutOfRangeException(nameof(value));if(appendStart>=0&&value<appendStart)throw new IOException("Truncating before append origin is not permitted.");NormalEffectAccess.Run("owned-file",path,"Write",()=>base.SetLength(value));}
 public override int ReadByte()=>NormalEffectAccess.Run("owned-file",path,"Read",()=>base.ReadByte());
 public override void WriteByte(byte value)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.WriteByte(value));
 public override void Flush()=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Flush());
 public override void Flush(bool flushToDisk)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Flush(flushToDisk));
 public override Task FlushAsync(CancellationToken ct)=>NormalEffectAccess.RunAsync("owned-file",path,"Write",()=>base.FlushAsync(ct));
}
