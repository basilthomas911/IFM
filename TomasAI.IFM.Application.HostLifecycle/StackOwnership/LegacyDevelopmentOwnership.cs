using System.Text.Json;

namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

/// <summary>Read-only fence for Development Managers started before the shared ownership gate existed.</summary>
public static class LegacyDevelopmentOwnership
{
    public static StackProcessIdentity[] Read(string workspace, string sessionFile)
    {
        if (!File.Exists(sessionFile)) return [];
        using var file = File.OpenRead(sessionFile);
        using var document = JsonDocument.Parse(file);
        var root = document.RootElement;
        if (root.GetProperty("SchemaVersion").GetInt32() != 1)
            throw new InvalidDataException("STACK.LEGACY_SESSION_VERSION_UNKNOWN");
        var managerPath = root.GetProperty("ManagerExecutablePath").GetString()!;
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace)) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!Path.GetFullPath(managerPath).StartsWith(prefix, comparison)) return [];
        var processes = new List<StackProcessIdentity>
        {
            new(root.GetProperty("ManagerProcessId").GetInt32(), root.GetProperty("ManagerStartedAtUtc").GetDateTimeOffset().UtcTicks, managerPath)
        };
        foreach (var child in root.GetProperty("Children").EnumerateArray())
            processes.Add(new(child.GetProperty("ProcessId").GetInt32(), child.GetProperty("StartedAtUtc").GetDateTimeOffset().UtcTicks,
                child.GetProperty("ExecutablePath").GetString()!));
        return processes.ToArray();
    }
}
