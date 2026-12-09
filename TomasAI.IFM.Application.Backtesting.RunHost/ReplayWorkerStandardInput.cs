using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Owns redirected Windows stdin. Console.In is a synchronized reader
/// whose ReadAsync can block its caller before startup. Anonymous process pipes
/// also are not overlapped handles, so cancelling a token alone cannot join a
/// pending physical read. A dedicated, explicitly cancellable reader owns it.</summary>
public sealed class ReplayWorkerStandardInput : TextReader, IAsyncDisposable
{
    readonly Channel<char> characters = Channel.CreateBounded<char>(new BoundedChannelOptions(4096)
        { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = false });
    readonly CancellationTokenSource stop = new();
    readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly object gate = new();
    readonly SafeFileHandle input;
    SafeWaitHandle? thread;
    Task? disposal;

    public ReplayWorkerStandardInput()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("BACKTEST.WORKER.WINDOWS_CONTROL_PIPE_REQUIRED");
        if (!Console.IsInputRedirected) throw new InvalidOperationException("BACKTEST.WORKER.REDIRECTED_STDIN_REQUIRED");
        var process = GetCurrentProcess(); var original = GetStdHandle(-10);
        if (original is 0 or -1 || !DuplicateHandle(process, original, process, out var owned, 0, false, 2))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "BACKTEST.WORKER.STDIN_HANDLE_DUPLICATION_FAILED");
        input = new(owned, ownsHandle: true);
        new Thread(ReadPhysical) { IsBackground = true, Name = "IFM backtesting control stdin" }.Start();
    }
    void ReadPhysical()
    {
        Exception? failure = null;
        try
        {
            var process = GetCurrentProcess();
            if (!DuplicateHandle(process, GetCurrentThread(), process, out var handle, 0, false, 2))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "BACKTEST.WORKER.STDIN_THREAD_HANDLE_FAILED");
            lock (gate) thread = new(handle, ownsHandle: true);
            using var file = new FileStream(input, FileAccess.Read, 4096, isAsync: false);
            using var reader = new StreamReader(file, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false, bufferSize: 4096);
            while (!stop.IsCancellationRequested)
            {
                var value = reader.Read(); // Only this dedicated owned thread can block.
                if (value < 0) break;
                characters.Writer.WriteAsync((char)value, stop.Token).AsTask().GetAwaiter().GetResult();
            }
        }
        catch (Exception error) when (stop.IsCancellationRequested && error is IOException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception error) { failure = error; }
        finally
        {
            lock (gate) { thread?.Dispose(); thread = null; }
            input.Dispose(); characters.Writer.TryComplete(failure);
            if (failure is null) exited.TrySetResult(); else exited.TrySetException(failure);
        }
    }
    public override async ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0) return 0;
        try
        {
            var value = await characters.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            buffer.Span[0] = value; return 1;
        }
        catch (ChannelClosedException error) when (error.InnerException is null) { return 0; }
    }
    public ValueTask DisposeAsync()
    { lock (gate) return new(disposal ??= StopAndJoinAsync()); }
    async Task StopAndJoinAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5), TimeProvider.System);
        while (!exited.Task.IsCompleted)
        {
            lock (gate)
                if (thread is { IsInvalid: false, IsClosed: false }) _ = CancelSynchronousIo(thread);
            // Repeating closes the cancellation/read-start race: a reader that
            // had not entered ReadFile at the first cancellation cannot escape.
            await Task.WhenAny(exited.Task, Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, deadline.Token)).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
        }
        await exited.Task.ConfigureAwait(false); stop.Dispose();
    }
    protected override void Dispose(bool disposing)
    { if (disposing) DisposeAsync().AsTask().GetAwaiter().GetResult(); base.Dispose(disposing); }
    [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern nint GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint GetStdHandle(int standardHandle);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DuplicateHandle(nint sourceProcess, nint source, nint targetProcess, out nint target, uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CancelSynchronousIo(SafeWaitHandle targetThread);
}
