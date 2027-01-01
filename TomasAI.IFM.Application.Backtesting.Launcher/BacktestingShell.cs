using System.Diagnostics;
using System.Text.Json;

/// <summary>Presentation-only launcher. Application ownership is acquired only by explicit --start.</summary>
internal static class BacktestingShell
{
    public static async Task<int> RunAsync(string[] arguments)
    {
        if (arguments.Length != 3 || arguments.Skip(1).Any(path => !Path.IsPathFullyQualified(path) || path.Any(char.IsControl)))
            throw new ArgumentException("Shell requires absolute configuration and dotnet executable paths.");
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(arguments[1]));
        var json = document.RootElement;
        var workspace = RequiredPath(json, "Workspace");
        var state = RequiredPath(json, "StateRoot");
        var ui = RequiredPath(json, "UiExecutablePath");
        if (!AllowsProfile(json) || string.Equals(Path.TrimEndingDirectorySeparator(state), Path.TrimEndingDirectorySeparator(workspace), StringComparison.OrdinalIgnoreCase) || state.StartsWith(Path.TrimEndingDirectorySeparator(workspace) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.SHELL.CONFIGURATION_INVALID");
        if (!File.Exists(ui) || !File.Exists(arguments[2])) throw new FileNotFoundException("Prepared shell executables are missing.");
        var start = new ProcessStartInfo(ui) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(ui)! };
        // Research receives no inherited provider/database capability. Preserve only OS runtime necessities.
        var operatingEnvironment = new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "ProgramFiles", "ProgramFiles(x86)", "SystemDrive", "ComSpec", "PATH", "PATHEXT", "HOMEDRIVE", "HOMEPATH", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS", "TZ", "LANG" }
            .Select(key => (Key: key, Value: Environment.GetEnvironmentVariable(key))).Where(row => row.Value is not null).ToArray();
        start.Environment.Clear();
        foreach (var row in operatingEnvironment) start.Environment[row.Key] = row.Value;
        start.Environment["DOTNET_ENVIRONMENT"] = "Backtesting";
        start.Environment["IFM_RUST_UI_MODE"] = "backtesting";
        start.Environment["IFM_BACKTEST_SHELL"] = "1";
        start.Environment["IFM_BACKTEST_APPLICATION_LAUNCHER"] = Path.Combine(state, "launcher", "Launcher", "TomasAI.IFM.Application.Backtesting.Launcher.exe");
        start.Environment["IFM_BACKTEST_APPLICATION_CONFIGURATION"] = Path.GetFullPath(arguments[1]);
        start.Environment["IFM_BACKTEST_DOTNET"] = Path.GetFullPath(arguments[2]);
        start.Environment["IFM_BACKTEST_DISCOVERY"] = Path.Combine(state, "control", "host.json");
        start.Environment["IFM_RESEARCH_RUNNER"] = json.TryGetProperty("ResearchRunnerExecutablePath", out _)
            ? RequiredPath(json, "ResearchRunnerExecutablePath")
            : Path.Combine(state, "launcher", "Research", "release", "TomasAI.IFM.Application.Backtesting.Research.Runner.exe");
        start.Environment["IFM_RESEARCH_ROOT"] = Path.Combine(state, "research");
        if (json.TryGetProperty("ResearchConfigurationPath", out var research) && research.ValueKind != JsonValueKind.Null)
        {
            var path = research.GetString()!;
            if (!Path.IsPathFullyQualified(path) || path.Any(char.IsControl)) throw new InvalidDataException("BACKTEST.SHELL.RESEARCH_CONFIGURATION_INVALID");
            start.Environment["IFM_RESEARCH_CONFIGURATION"] = path;
        }
        using var child = Process.Start(start) ?? throw new InvalidOperationException("BACKTEST.SHELL.UI_START_FAILED");
        await child.WaitForExitAsync();
        return child.ExitCode;
    }

    internal static bool AllowsProfile(JsonElement json)
    {
        var version = json.GetProperty("Version").GetInt32();
        var profile = json.TryGetProperty("ExecutionProfile", out var selected) ? selected.GetString() : "LegacyWorker";
        return version == 1 && profile == "LegacyWorker" || version == 2 && profile == "ResidentInMemory";
    }

    static string RequiredPath(JsonElement json, string key)
    {
        var value = json.GetProperty(key).GetString();
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value) || value.Any(char.IsControl))
            throw new InvalidDataException("BACKTEST.SHELL.ABSOLUTE_PATH_REQUIRED");
        return Path.GetFullPath(value);
    }
}
