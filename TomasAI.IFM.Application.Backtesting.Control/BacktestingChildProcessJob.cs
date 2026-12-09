using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Windows process-tree ownership, including abrupt debugger/controller
/// termination. Closing the controller's handle kills every remaining member.
/// Normal Stop still requests graceful drain and verifies an empty job first.</summary>
public sealed class BacktestingChildProcessJob : IDisposable
{
    readonly JobHandle? handle;
    bool empty;
    public BacktestingChildProcessJob()
    {
        if (!OperatingSystem.IsWindows()) return;
        handle = Native.CreateJobObject(IntPtr.Zero, null);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var limits = new Limits { Basic = new() { LimitFlags = 0x2000 } };
        if (!Native.SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf<Limits>()))
        { var error = Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error); }
    }
    public void Assign(Process process)
    {
        if (handle is not null && !Native.AssignProcessToJobObject(handle, process.Handle))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "BACKTEST.WORKER.JOB_ASSIGNMENT_FAILED");
    }
    public async Task TerminateAndJoinAsync(TimeSpan physicalBudget)
    {
        if (handle is null || empty) return;
        if (!Native.TerminateJobObject(handle, 1)) throw new Win32Exception(Marshal.GetLastWin32Error(), "BACKTEST.WORKER.JOB_TERMINATION_FAILED");
        using var deadline = new CancellationTokenSource(physicalBudget, TimeProvider.System);
        while (true)
        {
            if (!Native.QueryInformationJobObject(handle, 1, out var accounting, (uint)Marshal.SizeOf<Accounting>(), out _))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "BACKTEST.WORKER.JOB_EXIT_UNVERIFIED");
            if (accounting.ActiveProcesses == 0) { empty = true; return; }
            await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, deadline.Token).ConfigureAwait(false);
        }
    }
    public void Dispose() => handle?.Dispose();

    [StructLayout(LayoutKind.Sequential)] struct BasicLimits
    { public long ProcessTime, JobTime; public uint LimitFlags; public UIntPtr MinimumWorkingSet, MaximumWorkingSet; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)] struct Io
    { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)] struct Limits
    { public BasicLimits Basic; public Io Io; public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory; }
    [StructLayout(LayoutKind.Sequential)] struct Accounting
    { public long UserTime, KernelTime, PeriodUserTime, PeriodKernelTime; public uint PageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses; }
    sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    { private JobHandle() : base(true) { } protected override bool ReleaseHandle() => Native.CloseHandle(handle); }
    static class Native
    {
        [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern JobHandle CreateJobObject(IntPtr security, string? name);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetInformationJobObject(JobHandle handle, int information, ref Limits value, uint length);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool AssignProcessToJobObject(JobHandle job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool TerminateJobObject(JobHandle job, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool QueryInformationJobObject(JobHandle job, int information, out Accounting value, uint length, out uint returned);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool CloseHandle(IntPtr handle);
    }
}
