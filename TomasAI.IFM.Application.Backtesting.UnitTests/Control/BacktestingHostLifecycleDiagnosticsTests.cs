using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingHostLifecycleDiagnosticsTests
{
    [Fact]
    public void RetainsTriggerAndSanitizedExceptionTypesWithoutMessagesOrRequestSecrets()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ifm-host-diagnostics-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var current = Process.GetCurrentProcess();
            var observer = new BacktestingHostLifecycleDiagnostics(root, StackProcessIdentity.Capture(current));
            var failure = new InvalidOperationException("DO_NOT_RECORD_password_or_capability", new PostgresException("DO_NOT_RECORD_sql_message", "ERROR", "ERROR", "25006"));
            var task = Task.FromException(failure);
            observer.Record("ExitSelected", "Controller", task, failure: task.Exception);
            observer.Record("HostFailed", failure: failure);
            var content = File.ReadAllText(observer.Path); Assert.DoesNotContain("DO_NOT_RECORD", content);
            var rows = File.ReadLines(observer.Path).Select(line => JsonDocument.Parse(line)).ToArray();
            Assert.Equal(2, rows.Length); Assert.Equal("Controller", rows[0].RootElement.GetProperty("Trigger").GetString());
            Assert.Equal("Faulted", rows[0].RootElement.GetProperty("ControllerStatus").GetString());
            Assert.Contains("25006", content); Assert.Contains(typeof(InvalidOperationException).FullName!, content);
            Assert.StartsWith(System.IO.Path.Combine(root, "control", "host-lifecycle"), observer.Path);
            foreach (var row in rows) row.Dispose();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void ConcurrentTransitionsRemainSeparateJsonLinesAndRejectUnboundedCallerText()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ifm-host-diagnostics-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var current = Process.GetCurrentProcess(); var observer = new BacktestingHostLifecycleDiagnostics(root, StackProcessIdentity.Capture(current));
            Parallel.For(0, 32, _ => observer.Record("SupervisorStarted", controller: Task.CompletedTask));
            observer.Record("InvalidStage_with_secret", "secret-capability");
            var lines = File.ReadAllLines(observer.Path); Assert.Equal(32, lines.Length);
            foreach (var line in lines) { using var row = JsonDocument.Parse(line); Assert.Equal("SupervisorStarted", row.RootElement.GetProperty("Stage").GetString()); }
            Assert.DoesNotContain("secret", File.ReadAllText(observer.Path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
