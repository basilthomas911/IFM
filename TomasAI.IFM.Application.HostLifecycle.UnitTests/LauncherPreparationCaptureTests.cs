using System.Diagnostics;
using System.Reflection;

namespace TomasAI.IFM.Application.HostLifecycle.UnitTests;

public sealed class LauncherPreparationCaptureTests
{
    static void DeleteTemporary(string directory)
    {
        var target = Path.GetFullPath(directory);
        var root = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(target).StartsWith("ifm-preparation-pipes-", StringComparison.Ordinal)
            || new DirectoryInfo(target).LinkTarget is not null)
            throw new InvalidOperationException("Unexpected temporary cleanup target.");
        Directory.Delete(target, recursive: true);
    }

    static MethodInfo Method(string name) => Assembly.Load("TomasAI.IFM.Application.Backtesting.Launcher")
        .GetType("Program")!.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
        .Single(method => method.Name.Contains("g__" + name + "|", StringComparison.Ordinal));

    [Theory]
    [InlineData(0, true)]
    [InlineData(7, true)]
    [InlineData(0, false)]
    [InlineData(7, false)]
    public async Task Hidden_preparation_preserves_both_streams_and_actual_exit_code(int exitCode, bool preconfiguredPipes)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-preparation-pipes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var script = Path.Combine(directory, "build.ps1");
        await File.WriteAllTextAsync(script,
            "$ErrorActionPreference='Stop'; [Console]::Out.WriteLine('BUILD-OUTPUT'); [Console]::Error.WriteLine('BUILD-DIAGNOSTIC'); "
            + $"[Console]::Out.WriteLine('HASH:'+(Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash); exit {exitCode}");
        try
        {
            var start = (ProcessStartInfo)Method("PowerShell").Invoke(null, [directory, script, Array.Empty<string>()])!;
            Assert.True(start.CreateNoWindow);
            Assert.True(start.RedirectStandardOutput);
            Assert.True(start.RedirectStandardError);
            Assert.False(start.Environment.ContainsKey("PSModulePath"));
            if (!preconfiguredPipes)
            {
                start.RedirectStandardOutput=false;
                start.RedirectStandardError=false;
            }
            using var output = new StringWriter();
            using var errors = new StringWriter();
            var run = (Task)Method("RunOwnedPreparationAsync").Invoke(null, [start, null, output, errors])!;
            if (exitCode == 0) await run.WaitAsync(TimeSpan.FromSeconds(30));
            else
            {
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Contains("exit 7", failure.Message);
            }
            Assert.Contains("BUILD-OUTPUT", output.ToString());
            Assert.Contains("BUILD-DIAGNOSTIC", errors.ToString());
            Assert.Contains("HASH:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(script))), output.ToString());
        }
        finally { DeleteTemporary(directory); }
    }

    [Fact]
    public async Task Progress_larger_than_pipe_buffers_does_not_deadlock_hidden_build()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-preparation-pipes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var script = Path.Combine(directory, "build.ps1");
        await File.WriteAllTextAsync(script,
            "$line='x'*1024; for($i=0;$i -lt 256;$i++){[Console]::Out.WriteLine($line);[Console]::Error.WriteLine($line)}; exit 0");
        try
        {
            var start = (ProcessStartInfo)Method("PowerShell").Invoke(null, [directory, script, Array.Empty<string>()])!;
            using var output = new StringWriter();
            using var errors = new StringWriter();
            await ((Task)Method("RunOwnedPreparationAsync").Invoke(null, [start, null, output, errors])!).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(output.ToString().Length >= 256 * 1024);
            Assert.True(errors.ToString().Length >= 256 * 1024);
        }
        finally { DeleteTemporary(directory); }
    }
}
