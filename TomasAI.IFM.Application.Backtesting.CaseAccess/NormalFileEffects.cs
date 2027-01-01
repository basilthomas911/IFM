using System.Text;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;
public static class NormalFileEffects
{
 static IDisposable? PinIfDeclared(CaseAccessLease? lease,string path)=>lease?.Rule.Sha256 is not null?NormalEffectAccess.OpenPinnedRead("owned-file",path):null;
 static T Run<T>(string p,string m,Func<T> f){using var guard=NormalEffectAccess.Begin("owned-file",p,m);using var pin=m=="Read"?PinIfDeclared(guard,p):null;guard?.Fence();var value=f();guard?.Complete();return value;}
 static void Run(string p,string m,Action f)=>NormalEffectAccess.Run("owned-file",p,m,f);
 static Task RunAsync(string p,string m,Func<Task> f)=>NormalEffectAccess.RunAsync("owned-file",p,m,f);
 public static bool Exists(string? p)=>p is null?false:Run(p,"Read",()=>System.IO.File.Exists(p));
 public static FileAttributes GetAttributes(string p)=>Run(p,"Read",()=>System.IO.File.GetAttributes(p));
 public static string ReadAllText(string p)=>Run(p,"Read",()=>System.IO.File.ReadAllText(p));
 public static byte[] ReadAllBytes(string p)=>Run(p,"Read",()=>System.IO.File.ReadAllBytes(p));
 static async Task<T> ReadAsync<T>(string p,Func<Task<T>> f){using var guard=NormalEffectAccess.Begin("owned-file",p,"Read");using var pin=PinIfDeclared(guard,p);guard?.Fence();var value=await f().ConfigureAwait(false);guard?.Complete();return value;}
 public static Task<byte[]> ReadAllBytesAsync(string p,CancellationToken ct=default)=>ReadAsync(p,()=>System.IO.File.ReadAllBytesAsync(p,ct));
 public static Task<string> ReadAllTextAsync(string p,CancellationToken ct=default)=>ReadAsync(p,()=>System.IO.File.ReadAllTextAsync(p,ct));
 public static FileStream OpenRead(string p)=>Run(p,"Read",()=>new NormalFileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read));
 public static FileStream OpenStream(string p,FileMode mode,FileAccess access,FileShare share,int bufferSize=4096,FileOptions options=FileOptions.None)=>Run(p,access==FileAccess.Read?"Read":"Write",()=>new NormalFileStream(p,mode,access,share,bufferSize,options));
 public static FileStream OpenStream(string p,FileStreamOptions options)=>Run(p,options.Access==FileAccess.Read?"Read":"Write",()=>new NormalFileStream(p,options));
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
  using var lease=NormalEffectAccess.Begin("owned-file",p,"Read");using var pin=PinIfDeclared(lease,p);
  lease?.EndActivity();await using var iterator=System.IO.File.ReadLinesAsync(p,ct).GetAsyncEnumerator(ct);
  while(true){bool next;using(var activity=lease?.BeginActivity()){lease?.Fence();next=await iterator.MoveNextAsync().ConfigureAwait(false);lease?.Fence();}if(!next)break;yield return iterator.Current;}lease?.Complete();
 }
}
public static class NormalDirectoryEffects
{
 public static DirectoryInfo CreateDirectory(string p)=>NormalEffectAccess.Run("owned-file",p,"Provision",()=>System.IO.Directory.CreateDirectory(p));
 public static bool Exists(string? p)=>p is null?false:NormalEffectAccess.Run("owned-file",p,"Read",()=>System.IO.Directory.Exists(p));
 public static string GetCurrentDirectory()=>System.IO.Directory.GetCurrentDirectory(); // Process context only; no filesystem access.
 public static string[] GetDirectories(string p)=>NormalEffectAccess.Run("owned-file",p,"Read",()=>System.IO.Directory.GetDirectories(p));
 public static IEnumerable<string> EnumerateFiles(string p,string pattern="*",SearchOption searchOption=SearchOption.TopDirectoryOnly)
 {using var guard=NormalEffectAccess.Begin("owned-file",p,"Read");using var iterator=System.IO.Directory.EnumerateFiles(p,pattern,searchOption).GetEnumerator();guard?.EndActivity();while(true){bool next;using(var activity=guard?.BeginActivity()){guard?.Fence();next=iterator.MoveNext();guard?.Fence();}if(!next)break;yield return iterator.Current;}guard?.Complete();}
}
public sealed class NormalFileInfo(string path)
{public long Length=>NormalEffectAccess.Run("owned-file",path,"Read",()=>new System.IO.FileInfo(path).Length);
 public DirectoryInfo? Directory=>NormalEffectAccess.Run("owned-file",path,"Read",()=>new System.IO.FileInfo(path).Directory);
 public bool Exists=>NormalEffectAccess.Run("owned-file",path,"Read",()=>new System.IO.FileInfo(path).Exists);
 public FileAttributes Attributes=>NormalEffectAccess.Run("owned-file",path,"Read",()=>new System.IO.FileInfo(path).Attributes);
}
public sealed class NormalFileStream:FileStream
{
 readonly string path;
 static string Guard(string p,FileAccess a){NormalEffectAccess.Require("owned-file",p,a==FileAccess.Read?"Read":"Write");return p;}
 public NormalFileStream(string p,FileMode m,FileAccess a,FileShare s,int bufferSize=4096,FileOptions options=FileOptions.None):base(Guard(p,a),m,a,s,bufferSize,options){path=Path.GetFullPath(p);}
 public NormalFileStream(string p,FileStreamOptions options):base(Guard(p,options.Access),options){path=Path.GetFullPath(p);}
 public override int Read(byte[] b,int o,int c)=>NormalEffectAccess.Run("owned-file",path,"Read",()=>base.Read(b,o,c));
 public override int Read(Span<byte> b){using var l=NormalEffectAccess.Begin("owned-file",path,"Read");var n=base.Read(b);l?.Complete();return n;}
 public override Task<int> ReadAsync(byte[] b,int o,int c,CancellationToken ct)=>NormalEffectAccess.RunAsync("owned-file",path,"Read",()=>base.ReadAsync(b,o,c,ct));
 public override ValueTask<int> ReadAsync(Memory<byte> b,CancellationToken ct=default)=>NormalEffectAccess.InvokeAsync("owned-file",path,"Read",()=>base.ReadAsync(b,ct));
 public override void Write(byte[] b,int o,int c)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Write(b,o,c));
 public override void Write(ReadOnlySpan<byte> b){using var l=NormalEffectAccess.Begin("owned-file",path,"Write");base.Write(b);l?.Complete();}
 public override Task WriteAsync(byte[] b,int o,int c,CancellationToken ct)=>NormalEffectAccess.RunAsync("owned-file",path,"Write",()=>base.WriteAsync(b,o,c,ct));
 public override ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken ct=default)=>NormalEffectAccess.InvokeAsync("owned-file",path,"Write",()=>base.WriteAsync(b,ct));
 public override void SetLength(long value)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.SetLength(value));
 public override int ReadByte()=>NormalEffectAccess.Run("owned-file",path,"Read",()=>base.ReadByte());
 public override void WriteByte(byte value)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.WriteByte(value));
 public override void Flush()=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Flush());
 public override void Flush(bool flushToDisk)=>NormalEffectAccess.Run("owned-file",path,"Write",()=>base.Flush(flushToDisk));
 public override Task FlushAsync(CancellationToken ct)=>NormalEffectAccess.RunAsync("owned-file",path,"Write",()=>base.FlushAsync(ct));
}
