using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

/// <summary>Actual owned file actuator. Immutable source reads validate original bytes under a read-only lease before exposing data.</summary>
public sealed class CaseAccessFiles(CaseAccessSession access)
{
    public async Task<Stream> OpenImmutableReadAsync(string capability,string path,CancellationToken token=default)
    {
        var full=Path.GetFullPath(path);var lease=access.Begin(capability,full,"Read");FileStream? stream=null;
        try
        {
            if(lease.Rule.Sha256 is null||lease.Rule.Bytes is null)throw new CaseAccessException("ACCESS.FILE.IMMUTABLE_PIN_REQUIRED");
            RequireNoLinks(full);lease.Fence();stream=new(full,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);RequireHandlePath(stream,full);RequireNoLinks(full);
            if(stream.Length!=lease.Rule.Bytes)throw new CaseAccessException("ACCESS.FILE.LENGTH_MISMATCH");
            // Begin verified the exact pin once and retains its no-write-sharing handle for the session.
            // A new cursor must not rehash an entire immutable archive for every chunk/read.
            token.ThrowIfCancellationRequested();lease.Fence();
            stream.Position=0;lease.EndActivity();return new GuardedReadStream(stream,lease);
        }
        catch{stream?.Dispose();lease.Fail();lease.Dispose();throw;}
    }
    public async Task WriteNewAsync(string capability,string path,ReadOnlyMemory<byte> bytes,CancellationToken token=default)
    {
        var full=Path.GetFullPath(path);using var lease=access.Begin(capability,full,"Write");
        try
        {
            if(bytes.Length>4194304)throw new CaseAccessException("ACCESS.FILE.WRITE_BOUND");RequireNoLinks(full);lease.Fence();
            // Directory creation is a separate explicitly authorized actuator; this method never invents it.
            await using(var stream=new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.WriteThrough))
            {
                RequireHandlePath(stream,full);RequireNoLinks(full);
                for(var offset=0;offset<bytes.Length;offset+=65536){lease.Fence();await stream.WriteAsync(bytes.Slice(offset,Math.Min(65536,bytes.Length-offset)),token).ConfigureAwait(false);lease.Fence();}
                lease.Fence();await stream.FlushAsync(token).ConfigureAwait(false);stream.Flush(true);
            }
            lease.Complete();
        }
        catch{lease.Fail();throw;}
    }
    internal static void RequireNoLinks(string path)
    {
        for(string? p=Path.GetFullPath(path);p is not null;p=Path.GetDirectoryName(p))if((File.Exists(p)||Directory.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new CaseAccessException("ACCESS.FILE.REPARSE_POINT");
    }
    internal static void RequireHandlePath(FileStream stream,string expected)
    {
        if(!OperatingSystem.IsWindows())return;
        var buffer=new char[32768];var length=GetFinalPathNameByHandle(stream.SafeFileHandle,buffer,(uint)buffer.Length,0);
        if(length==0||length>=buffer.Length)throw new CaseAccessException("ACCESS.FILE.HANDLE_PATH_UNVERIFIED");
        var actual=new string(buffer,0,(int)length);if(actual.StartsWith("\\\\?\\UNC\\",StringComparison.Ordinal))actual="\\\\"+actual[8..];else if(actual.StartsWith("\\\\?\\",StringComparison.Ordinal))actual=actual[4..];
        if(!Path.GetFullPath(actual).Equals(Path.GetFullPath(expected),StringComparison.OrdinalIgnoreCase))throw new CaseAccessException("ACCESS.FILE.HANDLE_PATH_MISMATCH");
    }
    [DllImport("kernel32.dll",EntryPoint="GetFinalPathNameByHandleW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle handle,[Out]char[] buffer,uint length,uint flags);
    sealed class GuardedReadStream(FileStream inner,CaseAccessLease lease):Stream
    {
        bool closed;
        public override bool CanRead=>!closed;public override bool CanSeek=>!closed;public override bool CanWrite=>false;
        public override long Length=>inner.Length;public override long Position{get=>inner.Position;set{lease.Fence();inner.Position=value;}}
        public override int Read(byte[] buffer,int offset,int count){using var activity=lease.BeginActivity();lease.Fence();var read=inner.Read(buffer,offset,count);lease.Fence();return read;}
        public override int Read(Span<byte> buffer){using var activity=lease.BeginActivity();lease.Fence();var read=inner.Read(buffer);lease.Fence();return read;}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){using var activity=lease.BeginActivity();lease.Fence();var read=await inner.ReadAsync(buffer,token).ConfigureAwait(false);lease.Fence();return read;}
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)=>ReadAsync(buffer.AsMemory(offset,count),token).AsTask();
        public override long Seek(long offset,SeekOrigin origin){using var activity=lease.BeginActivity();lease.Fence();return inner.Seek(offset,origin);}
        public override void Flush()=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        protected override void Dispose(bool disposing){if(disposing&&!closed){closed=true;inner.Dispose();lease.Complete();lease.Dispose();}base.Dispose(disposing);}
        public override async ValueTask DisposeAsync(){if(!closed){closed=true;await inner.DisposeAsync().ConfigureAwait(false);lease.Complete();lease.Dispose();}GC.SuppressFinalize(this);}
    }
}
