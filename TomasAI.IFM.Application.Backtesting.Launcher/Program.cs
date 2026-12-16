using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

return await LaunchAsync(args);

static async Task<int> LaunchAsync(string[] arguments)
{
    if (arguments.Length < 3 || arguments[0] is not ("--start" or "--prepare-for-debug" or "--prepare-development" or "--shell"))
    { Console.Error.WriteLine("Usage: Backtesting.Launcher --start <configuration> <dotnet.exe> [--no-build], or --shell <configuration> <dotnet.exe>, or --prepare-for-debug <configuration> <expected debugger executable> <private env file>"); return 2; }
    try
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The debugger launcher requires Windows handle handoff.");
        if (arguments[0]=="--prepare-development") return await PrepareDevelopmentAsync(arguments);
        if (arguments[0]=="--shell") return await BacktestingShell.RunAsync(arguments);
        var externalUi = arguments.Contains("--external-ui", StringComparer.Ordinal);
        if (externalUi && (arguments[0] != "--start" || arguments.Length != 5 || !arguments.Contains("--no-build", StringComparer.Ordinal)))
            throw new ArgumentException("External UI requires an explicit no-build Application start.");
        foreach (var value in arguments.Skip(1).Where(value => value != "--no-build" && value != "--external-ui"))
            if (!Path.IsPathFullyQualified(value) || value.Any(char.IsControl)) throw new ArgumentException("Absolute local launch paths are required.");
        using var config = JsonDocument.Parse(await File.ReadAllBytesAsync(arguments[1]));
        var json = config.RootElement;
        var workspace = json.GetProperty("Workspace").GetString()!;
        var ownership = json.GetProperty("OwnershipDirectory").GetString()!;
        var state = json.GetProperty("StateRoot").GetString()!;
        var package = Path.Combine(state, "launcher");
        var host = Path.Combine(package, "Host", "TomasAI.IFM.Application.Backtesting.Host.dll");
        var legacy = json.GetProperty("LegacyDevelopmentSessions").EnumerateArray()
            .SelectMany(value => LegacyDevelopmentOwnership.Read(workspace, value.GetString()!)).ToArray();
        using var preparation = StackPreparationLease.Acquire(workspace, StackMode.Backtesting, ownership);
        using var lease = StackSessionLease.Acquire(workspace, StackMode.Backtesting, ownership, legacy, preparation: preparation);
        if (!arguments.Contains("--no-build", StringComparer.Ordinal))
        {
            var build = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workspace };
            foreach (var value in new[] { "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(workspace,"scripts","Backtesting","Prepare-IFMBacktesting.ps1"), "-ConfigurationPath", arguments[1], "-PackageOnly" }) build.ArgumentList.Add(value);
            await RunOwnedPreparationAsync(build,lease);
        }
        if (!File.Exists(host)) throw new FileNotFoundException("Prepared Backtesting control host is missing.", host);
        var pipe = "IFM.Backtesting.Prepared." + Guid.NewGuid().ToString("N");
        var nonce = Guid.NewGuid();
        if (arguments[0] == "--prepare-for-debug")
        {
            if (arguments.Length != 4) throw new ArgumentException("An absolute private debugger environment file is required.");
            var envFile = Path.GetFullPath(arguments[3]);
            if (!envFile.StartsWith(Path.GetFullPath(package) + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Debugger handoff files must remain inside the owned Backtesting package.");
            Directory.CreateDirectory(Path.GetDirectoryName(envFile)!);
            var text = $"{StackSessionLease.HandoffPipeVariable}={pipe}\n{StackSessionLease.HandoffNonceVariable}={nonce}\n{StackSessionLease.HandoffParentVariable}={Environment.ProcessId}\n";
            await File.WriteAllTextAsync(envFile, text, new UTF8Encoding(false));
            await File.WriteAllTextAsync(envFile + ".ready.json", JsonSerializer.Serialize(new { Version=1, Parent=StackProcessIdentity.Capture(Process.GetCurrentProcess()), Configuration=Path.GetFullPath(arguments[1]) }));
            Console.WriteLine("Backtesting package prepared; exclusive ownership is retained for the debugger handoff.");
            await lease.ExportToAwaitingLaunchAsync(arguments[2], pipe, nonce, default);
            return 0;
        }
        var start = new ProcessStartInfo(arguments[2]) { UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=workspace };
        start.ArgumentList.Add(host); start.ArgumentList.Add("--configuration"); start.ArgumentList.Add(arguments[1]);
        if (externalUi)
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable("IFM_BACKTEST_EXTERNAL_UI_PID"), out var uiPid))
                throw new ArgumentException("An exact external UI process is required.");
            using var uiProcess = Process.GetProcessById(uiPid);
            var identity = StackProcessIdentity.Capture(uiProcess);
            if (!json.TryGetProperty("UiExecutablePath", out var uiPath) || !string.Equals(identity.ExecutablePath, Path.GetFullPath(uiPath.GetString()!), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("BACKTEST.SHELL.UI_IDENTITY_CHANGED");
            start.ArgumentList.Add("--external-ui");
            start.ArgumentList.Add(identity.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(identity.StartedUtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        start.Environment[StackSessionLease.HandoffPipeVariable]=pipe;
        start.Environment[StackSessionLease.HandoffNonceVariable]=nonce.ToString();
        start.Environment[StackSessionLease.HandoffParentVariable]=Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Backtesting control host could not start.");
        await lease.ExportToProcessAsync(child,pipe,nonce,default);
        // The host now owns the real duplicated handles and all of its children.
        await child.WaitForExitAsync(); return child.ExitCode;
    }
    catch (Exception error)
    { Console.Error.WriteLine("Backtesting launch failed: " + error.Message); return 1; }
}

static async Task<int> PrepareDevelopmentAsync(string[] arguments)
{
    if(arguments.Length!=4 || arguments.Skip(1).Any(value=>!Path.IsPathFullyQualified(value)||value.Any(char.IsControl)))
        throw new ArgumentException("Development preparation requires absolute workspace, debugger executable and private environment paths.");
    var workspace=Path.GetFullPath(arguments[1]);
    var ownership=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TomasAI","IFM","StackOwnership");
    var legacyPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TomasAI","IFM","Development","server-manager-session.json");
    var environmentFile=Path.GetFullPath(arguments[3]);
    if(!environmentFile.StartsWith(Path.GetFullPath(ownership)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Development handoff metadata must stay in the shared private ownership directory.");
    using var preparation=StackPreparationLease.Acquire(workspace,StackMode.Development,ownership);
    var legacy=LegacyDevelopmentOwnership.Read(workspace,legacyPath);
    var legacyStates=legacy.Select(identity=>new StackProcessInspector().Inspect(identity)).ToArray();
    if(legacyStates.Any(state=>state==ProcessIdentityStatus.Unverified))
        throw new InvalidOperationException("STACK.LEGACY_OWNER_OR_WORKERS_UNVERIFIED");
    if(legacyStates.Any(state=>state==ProcessIdentityStatus.Live))
    {
        // Preserve the existing explicit Development restart semantics. This
        // script validates and stops only its owned Development processes.
        var stop=PowerShell(workspace,Path.Combine(workspace,"scripts","Development","Stop-IFMDevelopment.ps1"),"-VerifyStopped");
        await RunOwnedPreparationAsync(stop,null);
    }
    using var lease=StackSessionLease.Acquire(workspace,StackMode.Development,ownership,
        LegacyDevelopmentOwnership.Read(workspace,legacyPath),preparation:preparation);
    await RunOwnedPreparationAsync(PowerShell(workspace,Path.Combine(workspace,"scripts","Development","Prepare-IFMDevelopmentDebug.ps1"),"-PackageOnly"),lease);
    var manager=Path.Combine(workspace,".artifacts","rust-marketdata-development","Manager","IFMServerManager.dll");
    if(!File.Exists(manager))throw new FileNotFoundException("Prepared Development Manager is missing.",manager);
    var pipe="IFM.Development.Prepared."+Guid.NewGuid().ToString("N");var nonce=Guid.NewGuid();
    Directory.CreateDirectory(Path.GetDirectoryName(environmentFile)!);
    await File.WriteAllTextAsync(environmentFile,$"{StackSessionLease.HandoffPipeVariable}={pipe}\n{StackSessionLease.HandoffNonceVariable}={nonce}\n{StackSessionLease.HandoffParentVariable}={Environment.ProcessId}\n",new UTF8Encoding(false));
    await File.WriteAllTextAsync(environmentFile+".ready.json",JsonSerializer.Serialize(new {Version=1,Parent=StackProcessIdentity.Capture(Process.GetCurrentProcess()),Workspace=workspace}));
    Console.WriteLine("Development prepared with retained exclusive ownership; awaiting debugger handoff.");
    await lease.ExportToAwaitingLaunchAsync(arguments[2],pipe,nonce,default);return 0;
}

static ProcessStartInfo PowerShell(string workspace,string script,params string[] arguments)
{
    var start=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=workspace,
        RedirectStandardOutput=true,RedirectStandardError=true};
    // Windows PowerShell must discover its Desktop modules, not inherit the
    // Core module path of a PowerShell 7 process that launched this .NET host.
    start.Environment.Remove("PSModulePath");
    foreach(var value in new[]{"-NoLogo","-NoProfile","-ExecutionPolicy","Bypass","-File",script}.Concat(arguments))start.ArgumentList.Add(value);
    return start;
}

static async Task RunOwnedPreparationAsync(ProcessStartInfo start,StackSessionLease? lease,
    TextWriter? output=null,TextWriter? errors=null)
{
    // Every preparation entry, including --start, must configure pipes before
    // launch. Reading an inherited stream can throw before cleanup can join it.
    start.UseShellExecute=false;
    start.CreateNoWindow=true;
    start.RedirectStandardOutput=true;
    start.RedirectStandardError=true;
    start.Environment.Remove("PSModulePath");
    StackProcessIdentity? parent=null;
    if(int.TryParse(Environment.GetEnvironmentVariable("IFM_STACK_PREPARATION_PARENT_PID"),out var parentId))
    {using var process=Process.GetProcessById(parentId);parent=StackProcessIdentity.Capture(process);}
    using var child=Process.Start(start)??throw new InvalidOperationException("Owned preparation process could not start.");
    lease?.TrackChild(StackProcessIdentity.Capture(child));
    // A hidden preparation process has no console to inherit. Give its build
    // tools real pipes, and drain both concurrently so progress cannot block it.
    var stdout=ForwardAsync(child.StandardOutput,output??Console.Out);
    var stderr=ForwardAsync(child.StandardError,errors??Console.Error);
    var inspector=new StackProcessInspector();
    using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(45));
    try
    {
        while(!child.HasExited)
        {
            if(stdout.IsFaulted)await stdout;
            if(stderr.IsFaulted)await stderr;
            if(parent is not null&&inspector.Inspect(parent)!=ProcessIdentityStatus.Live)
                throw new OperationCanceledException("The owning preparation task exited before its build completed.");
            await Task.Delay(250,deadline.Token);child.Refresh();
        }
        await child.WaitForExitAsync();
        await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(30));
        if(child.ExitCode!=0)throw new InvalidOperationException($"Owned preparation failed (exit {child.ExitCode}); no application was launched.");
    }
    catch
    {
        if(!child.HasExited)child.Kill(entireProcessTree:true);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try { await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(30)); }
        catch { /* Preserve the original preparation/ownership failure after bounded pipe cleanup. */ }
        throw;
    }

    static async Task ForwardAsync(StreamReader source,TextWriter destination)
    {
        while(await source.ReadLineAsync() is {} line)await destination.WriteLineAsync(line);
    }
}
