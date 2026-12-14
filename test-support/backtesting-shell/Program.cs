using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

// Inert subprocess fixture: invokes only the compiled host's UI-attachment guard, never RunAsync.
if (args.Length > 0 && args[0] == "--inspect-ui")
{
    var directory = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
    AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
    {
        var path = Path.Combine(directory, new AssemblyName(request.Name).Name + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    };
    try
    {
        var host = Assembly.LoadFrom(args[1]);
        var method = host.GetType("BacktestingHostProgram", throwOnError: true)!.GetMethod("OpenExternalUi", BindingFlags.Static | BindingFlags.NonPublic)!;
        var options = JsonSerializer.Deserialize(JsonSerializer.Serialize(new { UiExecutablePath = args[4] }), method.GetParameters()[1].ParameterType)!;
        var hostArguments = args[2] == "none" ? new[] { "--configuration", "unused" }
            : new[] { "--configuration", "unused", "--external-ui", args[2], args[3] };
        using var process = (Process?)method.Invoke(null, [hostArguments, options]);
        Console.WriteLine(JsonSerializer.Serialize(new { Attached = process is not null, ProcessId = process?.Id }));
        return 0;
    }
    catch (TargetInvocationException error)
    {
        Console.Error.WriteLine(error.InnerException?.Message);
        return 1;
    }
}
var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
    .ToDictionary(row => (string)row.Key, row => (string?)row.Value);
File.WriteAllText(Path.Combine(Path.GetTempPath(), "ifm-shell-probe-environment.json"), JsonSerializer.Serialize(environment));
return 0;
