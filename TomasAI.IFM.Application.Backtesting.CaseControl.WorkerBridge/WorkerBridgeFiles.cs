using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

public static class WorkerBridgeFiles
{
    public static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    public static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static bool IsHash(string? value)=>value is{Length:64}&&value.All(char.IsAsciiHexDigitLower);
    public static void Fail(string code)=>throw new CaseControlException(503,code,code);
    public static void RequireNoLinks(string path)
    {
        for(var part=Path.GetFullPath(path);!string.IsNullOrEmpty(part);part=Path.GetDirectoryName(part))
            if((File.Exists(part)||Directory.Exists(part))&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)Fail("WORKER.BRIDGE.LINK_FORBIDDEN");
    }
    public static string Owned(string root,string path)
    {
        var full=Path.GetFullPath(path);var parent=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!Path.IsPathFullyQualified(path)||!full.StartsWith(parent,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))Fail("WORKER.BRIDGE.PATH_NOT_OWNED");
        RequireNoLinks(full);return full;
    }
    public static async Task VerifyPinAsync(WorkerPinnedFile pin,CancellationToken token)
    {
        if(!Path.IsPathFullyQualified(pin.Path)||pin.Bytes is <1 or >536870912||!IsHash(pin.Sha256))Fail("WORKER.BRIDGE.PIN_INVALID");
        RequireNoLinks(pin.Path);await using var input=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        if(input.Length!=pin.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(input,token))!=pin.Sha256)Fail("WORKER.BRIDGE.PIN_CHANGED");RequireNoLinks(pin.Path);
    }
    public static async Task<byte[]> ReadAsync(string path,CancellationToken token,int maximum=4194304)
    {
        RequireNoLinks(path);await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
        if(input.Length is <1||input.Length>maximum)Fail("WORKER.BRIDGE.FILE_BOUND");var bytes=new byte[checked((int)input.Length)];await input.ReadExactlyAsync(bytes,token);
        var reader=new Utf8JsonReader(bytes,new JsonReaderOptions{MaxDepth=48});var stack=new Stack<HashSet<string>>();
        while(reader.Read())
        {if(reader.TokenType==JsonTokenType.StartObject)stack.Push(new(StringComparer.Ordinal));else if(reader.TokenType==JsonTokenType.EndObject)stack.Pop();else if(reader.TokenType==JsonTokenType.PropertyName&&!stack.Peek().Add(reader.GetString()!))Fail("WORKER.BRIDGE.DUPLICATE_JSON");}
        return bytes;
    }
    public static async Task<T> ReadAsync<T>(string path,CancellationToken token)=>JsonSerializer.Deserialize<T>(await ReadAsync(path,token),Json)??throw new CaseControlException(503,"WORKER.BRIDGE.NULL_RECEIPT","Worker receipt missing.");
    public static async Task WriteImmutableAsync<T>(string path,T value,CancellationToken token)
    {
        RequireNoLinks(path);Directory.CreateDirectory(Path.GetDirectoryName(path)!);RequireNoLinks(path);var bytes=JsonSerializer.SerializeToUtf8Bytes(value,Json);
        if(File.Exists(path)){if(!(await File.ReadAllBytesAsync(path,token)).AsSpan().SequenceEqual(bytes))Fail("WORKER.BRIDGE.IMMUTABLE_CONFLICT");return;}
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";RequireNoLinks(temp);
        await using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.WriteThrough))
        {await file.WriteAsync(bytes,token);await file.FlushAsync(token);file.Flush(true);}
        RequireNoLinks(temp);RequireNoLinks(path);try{File.Move(temp,path);}catch(IOException)when(File.Exists(path)){if(!(await File.ReadAllBytesAsync(path,token)).AsSpan().SequenceEqual(bytes))Fail("WORKER.BRIDGE.IMMUTABLE_CONFLICT");}
    }
    public static void CreatePrivateCapability(string path)
    {
        RequireNoLinks(path);Directory.CreateDirectory(Path.GetDirectoryName(path)!);RequireNoLinks(path);
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        if(OperatingSystem.IsWindows())
        {
            var acl=new FileSecurity();acl.SetAccessRuleProtection(true,false);acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),FileSystemRights.FullControl,AccessControlType.Allow));new FileInfo(path).SetAccessControl(acl);
        }
        else File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        stream.Write(System.Text.Encoding.ASCII.GetBytes(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))));stream.Flush(true);
    }
    public static async Task<string> CapabilityHashAsync(string path,CancellationToken token)
    {
        RequireNoLinks(path);if(new FileInfo(path).Length!=64)Fail("WORKER.BRIDGE.CAPABILITY_INVALID");var bytes=await File.ReadAllBytesAsync(path,token);if(bytes.Length!=64||bytes.Any(value=>!(value is >=(byte)'0' and <=(byte)'9' or >=(byte)'a' and <=(byte)'f')))Fail("WORKER.BRIDGE.CAPABILITY_INVALID");
        if(OperatingSystem.IsWindows())
        {
            var allowed=new[]{WindowsIdentity.GetCurrent().User!.Value,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null).Value};
            foreach(FileSystemAccessRule rule in new FileInfo(path).GetAccessControl().GetAccessRules(true,true,typeof(SecurityIdentifier)))
                if(rule.AccessControlType==AccessControlType.Allow&&(rule.FileSystemRights&FileSystemRights.ReadData)!=0&&!allowed.Contains(rule.IdentityReference.Value,StringComparer.Ordinal))Fail("WORKER.BRIDGE.CAPABILITY_NOT_PRIVATE");
        }
        else if((File.GetUnixFileMode(path)&(UnixFileMode.GroupRead|UnixFileMode.OtherRead|UnixFileMode.GroupWrite|UnixFileMode.OtherWrite))!=0)Fail("WORKER.BRIDGE.CAPABILITY_NOT_PRIVATE");
        return Hash(bytes);
    }
}
