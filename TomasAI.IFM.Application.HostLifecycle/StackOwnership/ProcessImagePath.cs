using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

internal static class ProcessImagePath
{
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
}
