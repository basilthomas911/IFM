using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class PlatformRuntimeInspection
{
    public static int Run()
    {
        if(!OperatingSystem.IsWindows()||RuntimeInformation.ProcessArchitecture!=Architecture.X64)throw new PlatformNotSupportedException("The selected frozen platform package is win-x64.");
        // Constructors only. No connection Open/Bind, management query, IFM host, native replay, or business clock is started.
        using var sql=new Microsoft.Data.SqlClient.SqlConnection();
        _=new System.DirectoryServices.Protocols.LdapDirectoryIdentifier("localhost");
        _=new System.Management.ManagementPath("Win32_Process");
        using var cache=new System.Runtime.Caching.MemoryCache("IFM-W13-Platform-"+Guid.NewGuid().ToString("N"));
        var assemblies=new[]{typeof(Microsoft.Data.SqlClient.SqlConnection).Assembly,typeof(System.DirectoryServices.Protocols.LdapDirectoryIdentifier).Assembly,
            typeof(System.Management.ManagementPath).Assembly,typeof(System.Runtime.Caching.MemoryCache).Assembly};
        var rows=assemblies.Select(assembly=>
        {
            var path=Path.GetFullPath(assembly.Location);
            if(!string.Equals(Path.GetDirectoryName(path),Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("W13.PLATFORM.AMBIENT_RESOLUTION");
            return new{Name=assembly.GetName().Name,Path=path,Sha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))};
        }).ToArray();
        var native=Path.Combine(AppContext.BaseDirectory,"Microsoft.Data.SqlClient.SNI.dll");var handle=NativeLibrary.Load(native);NativeLibrary.Free(handle);
        Console.WriteLine(JsonSerializer.Serialize(new{Status="PlatformDependencyResolutionVerified",Platform="win-x64",Assemblies=rows,
            Native=new{Path=native,Sha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(native)))},NormalApplicationStarted=false,NetworkConnectionsOpened=false}));
        return 0;
    }
}
