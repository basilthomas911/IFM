using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
if(!OperatingSystem.IsWindows()||args.Length!=4||!int.TryParse(args[0],out var pid)||pid<1||!long.TryParse(args[1],out var ticks)||!Path.IsPathFullyQualified(args[2])||args[3].Length!=64)return 2;
using var target=Process.GetProcessById(pid);
if(target.HasExited||target.StartTime.ToUniversalTime().Ticks!=ticks||!Path.GetFullPath(target.MainModule!.FileName).Equals(Path.GetFullPath(args[2]),StringComparison.OrdinalIgnoreCase)||Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(args[2])))!=args[3])return 3;
Native.FreeConsole();
if(!Native.AttachConsole((uint)pid)){Console.Error.WriteLine("ATTACH_CONSOLE_WIN32_"+Marshal.GetLastWin32Error());return 4;}
try
{
 if(!Native.SetConsoleCtrlHandler(IntPtr.Zero,true))return 5;
 if(target.HasExited||target.StartTime.ToUniversalTime().Ticks!=ticks)return 6;
 if(!Native.GenerateConsoleCtrlEvent(0,0))return 7;
 if(!target.WaitForExit(15000))return 8;
 Console.WriteLine("OWNED_NATS_CTRL_C_JOINED");return 0;
}
finally{Native.FreeConsole();}
internal static class Native
{
 [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool AttachConsole(uint pid);
 [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool FreeConsole();
 [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool SetConsoleCtrlHandler(IntPtr handler,bool add);
 [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool GenerateConsoleCtrlEvent(uint kind,uint group);
}
