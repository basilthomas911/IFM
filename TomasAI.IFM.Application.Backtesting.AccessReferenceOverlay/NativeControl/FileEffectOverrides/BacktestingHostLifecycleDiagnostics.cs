using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Bounded physical-host diagnostics retained outside mutable run data.
/// Never records exception messages, request bodies, credentials or capabilities.</summary>
public sealed class BacktestingHostLifecycleDiagnostics
{
    readonly object sync = new();
    readonly StackProcessIdentity identity;
    readonly TimeProvider physicalClock;
    int unavailable;
    public string Path { get; }
    public BacktestingHostLifecycleDiagnostics(string stateRoot, StackProcessIdentity identity, TimeProvider? physicalClock = null)
    {
        if (!System.IO.Path.IsPathFullyQualified(stateRoot)) throw new ArgumentException("Absolute state root required.", nameof(stateRoot));
        this.identity = identity; this.physicalClock = physicalClock ?? TimeProvider.System;
        Path = System.IO.Path.Combine(stateRoot, "control", "host-lifecycle", $"{identity.ProcessId}-{identity.StartedUtcTicks}.jsonl");
    }

    public void Record(string stage, string? trigger = null, Task? controller = null, Process? ui = null, Exception? failure = null)
    {
        try
        {
            if (stage.Length is < 1 or > 64 || stage.Any(character => !char.IsAsciiLetterOrDigit(character)))
                throw new ArgumentException("Diagnostic stage must be a bounded literal.", nameof(stage));
            if (trigger is not (null or "Controller" or "Ui" or "HostShutdown"))
                throw new ArgumentException("Diagnostic trigger must be a known lifecycle source.", nameof(trigger));
            int? exitCode = null;
            try { if (ui?.HasExited == true) exitCode = ui.ExitCode; }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            var errors = new List<object>();
            for (var current = failure; current is not null && errors.Count < 4; current = current.InnerException)
                errors.Add(new { Type = current.GetType().FullName, current.HResult,
                    SqlState = current is PostgresException pg ? pg.SqlState : null,
                    NativeErrorCode = current is System.ComponentModel.Win32Exception native ? (int?)native.NativeErrorCode : null,
                    Stack = new StackTrace(current, false).GetFrames()?.Take(32)
                        .Select(frame => frame.GetMethod()).Where(method => method is not null)
                        .Select(method => method!.DeclaringType?.FullName + "." + method.Name).ToArray() });
            // Explicit physical operational observation; never a replay/business timestamp.
            var row = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, PhysicalUtc = physicalClock.GetUtcNow(),
                identity.ProcessId, identity.StartedUtcTicks, Stage = stage, Trigger = trigger,
                ControllerStatus = controller?.Status.ToString(), UiProcessId = ui?.Id, UiExitCode = exitCode, Errors = errors });
            if (row.Length > 24576) throw new InvalidDataException("Host lifecycle diagnostic row is unbounded.");
            lock (sync)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(Path, FileMode.Append, FileAccess.Write, FileShare.Read);
                if (file.Length + row.Length + 1 > 1048576) throw new InvalidDataException("Host lifecycle diagnostics exceed their byte budget.");
                file.Write(row); file.WriteByte((byte)'\n'); file.Flush(true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (Interlocked.Exchange(ref unavailable, 1) == 0)
                Console.Error.WriteLine("BACKTEST.HOST.LIFECYCLE_DIAGNOSTICS_UNAVAILABLE: " + error.GetType().Name);
        }
    }
}
