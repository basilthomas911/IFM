using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

internal static class ProcessImagePath
{
    internal static string ResolveExistingFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows()) return fullPath;
        using var file = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        var buffer = new char[32768];
        var length = GetFinalPathNameByHandle(file, buffer, buffer.Length, 0);
        if (length == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        if (length >= buffer.Length) throw new PathTooLongException("Prepared executable identity exceeds its path bound.");
        var resolved = new string(buffer, 0, checked((int)length));
        if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + resolved[8..];
        return resolved.StartsWith(@"\\?\", StringComparison.Ordinal) ? resolved[4..] : resolved;
    }

    internal static string Read(Process process)
    {
        if (!OperatingSystem.IsWindows())
            return process.MainModule?.FileName ?? throw new InvalidOperationException("Process executable identity is unavailable.");
        // The kernel knows the image path before the child initializes its module list.
        // Process.MainModule may still be null immediately after Process.Start.
        var buffer = new char[32768];
        var length = buffer.Length;
        if (!QueryFullProcessImageName(process.SafeHandle, 0, buffer, ref length))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return new string(buffer, 0, length);
    }

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, [Out] char[] path, ref int size);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, int size, uint flags);
}
