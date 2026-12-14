using System.Diagnostics;
using System.Text.Json;

namespace TomasAI.IFM.IntegrationTesting;

/// <summary>Cross-process admission and recoverable ownership for disposable test containers only.</summary>
public sealed class TestContainerLease : IAsyncDisposable
{
    internal sealed record Owner(int Version, string Run, int Pid, long Started, string Machine,
        string[] Containers, bool Released, string? GuardianToken=null);
    internal sealed record CommandResult(int ExitCode, string Output, string Error);
    internal sealed record Dependencies(string Directory,
        Func<IReadOnlyList<string>, Task<CommandResult>> Docker, Func<int,long,bool> IsAbsent, bool WatchOwner=false);
    readonly Dependencies dependencies;
    readonly List<FileStream> slots;
    readonly string receipt;
    Owner owner;
    int disposed;
    const int Capacity = 3;
    internal const string ManagedLabel = "ifm.integration.managed";
    internal static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "TestContainers");

    TestContainerLease(Dependencies dependencies, Owner owner, List<FileStream> slots)
    {
        this.dependencies=dependencies; this.owner=owner; this.slots=slots;
        receipt=Path.Combine(dependencies.Directory,owner.Run+".json");
    }

    /// <summary>Labels required on each container owned by this lease.</summary>
    public string[] DockerLabels => ["--label",ManagedLabel+"=v1","--label","ifm.integration.run="+owner.Run,
        "--label","ifm.integration.owner="+owner.Pid+":"+owner.Started];

    /// <summary>Claims at most three Scylla nodes across all cooperating test processes, before creating resources.</summary>
    public static Task<TestContainerLease> AcquireAsync(string run, string[] containers, int scyllaNodes,
        CancellationToken token=default)
        => AcquireAsync(new(DefaultDirectory,ExecuteDockerAsync,IsOriginalProcessAbsent,true),run,containers,scyllaNodes,token);

    internal static async Task<TestContainerLease> AcquireAsync(Dependencies dependencies, string run,
        string[] containers, int scyllaNodes, CancellationToken token=default)
    {
        if(run.Length is <12 or >32 || !run.All(char.IsAsciiHexDigitLower) || containers.Length==0
            || containers.Any(name=>!ValidName(name,run)) || scyllaNodes is <0 or >Capacity)
            throw new ArgumentException("Only explicit uniquely named test containers can acquire ownership.");
        Directory.CreateDirectory(dependencies.Directory);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromHours(2));
        while(true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            using var admission=await LockAsync(Path.Combine(dependencies.Directory,"admission.lock"),deadline.Token).ConfigureAwait(false);
            await ReapAsync(dependencies).ConfigureAwait(false);
            var held=new List<FileStream>();
            try
            {
                for(var index=0;index<Capacity && held.Count<scyllaNodes;index++)
                    if(TryLock(Path.Combine(dependencies.Directory,$"scylla-{index}.lock")) is {} file) held.Add(file);
                if(held.Count==scyllaNodes)
                {
                    if(scyllaNodes>0)
                    {
                        var probe=await dependencies.Docker(["run","--rm","--network","none","--entrypoint","cat","nats:2.12.0-alpine",
                            "/proc/sys/fs/aio-nr","/proc/sys/fs/aio-max-nr"]).ConfigureAwait(false);
                        var values=probe.Output.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                        if(probe.ExitCode!=0 || values.Length!=2 || !long.TryParse(values[0],out var used) || !long.TryParse(values[1],out var maximum))
                            throw new IOException("Cannot verify Docker host native AIO headroom; no test database was started.");
                        var required=scyllaNodes*65536L+32768;
                        if(maximum-used<required)
                            throw new IOException($"Insufficient Docker native AIO headroom: reserved={used}, limit={maximum}, required additional={required}. No quota was changed or test database started.");
                    }
                    using var process=Process.GetCurrentProcess();
                    var owner=new Owner(1,run,process.Id,process.StartTime.ToUniversalTime().Ticks,Environment.MachineName,containers,false,Guid.NewGuid().ToString("N"));
                    var lease=new TestContainerLease(dependencies,owner,held);
                    if(File.Exists(lease.receipt)) throw new IOException("Test ownership already exists for this run.");
                    WriteOwner(lease.receipt,owner);
                    if(dependencies.WatchOwner)
                    {
                        try{await StartGuardianAsync(lease.receipt,owner.GuardianToken!,deadline.Token).ConfigureAwait(false);}
                        catch{File.Delete(lease.receipt);throw;}
                    }
                    return lease;
                }
            }
            catch { foreach(var file in held)file.Dispose(); throw; }
            foreach(var file in held)file.Dispose();
            admission.Dispose();
            await Task.Delay(100,deadline.Token).ConfigureAwait(false);
        }
    }

    static bool ValidName(string name,string run) => name.StartsWith("ifm-",StringComparison.Ordinal)
        && name.EndsWith("-"+run,StringComparison.Ordinal) && name.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-');
    static FileStream? TryLock(string path) {try{return new(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){return null;}}
    static async Task<FileStream> LockAsync(string path,CancellationToken token)
    {while(true){token.ThrowIfCancellationRequested();if(TryLock(path) is {} file)return file;await Task.Delay(50,token).ConfigureAwait(false);}}

    internal static async Task ReapAsync(Dependencies dependencies)
    {
        foreach(var path in Directory.EnumerateFiles(dependencies.Directory,"*.json"))
        {
            var stem=Path.GetFileNameWithoutExtension(path);
            if(stem.Length is <12 or >32 || !stem.All(char.IsAsciiHexDigitLower))continue;
            var record=JsonSerializer.Deserialize<Owner>(await File.ReadAllTextAsync(path).ConfigureAwait(false))
                ?? throw new InvalidDataException("Invalid test-container owner receipt.");
            if(record.Version!=1 || record.Machine!=Environment.MachineName || record.Pid<=0 || record.Started<=0
                || Path.GetFileName(path)!=record.Run+".json" || record.Containers.Length==0 || record.Containers.Any(n=>!ValidName(n,record.Run)))
                throw new InvalidDataException("Unverified test-container owner receipt; no container was removed.");
            if(!record.Released && !dependencies.IsAbsent(record.Pid,record.Started))continue;
            await CleanupAsync(dependencies,record).ConfigureAwait(false);
            File.Delete(path);
        }
    }

    /// <summary>Removes one verified fixture resource while retaining ownership and capacity for its replacement.</summary>
    public async Task RemoveContainerAsync(string name)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);
        if(!owner.Containers.Contains(name,StringComparer.Ordinal))
            throw new ArgumentException("The container is not owned by this test lease.",nameof(name));
        await CleanupAsync(dependencies,owner with{Containers=[name]}).ConfigureAwait(false);
    }

    static async Task CleanupAsync(Dependencies dependencies,Owner owner)
    {
        var failures=new List<Exception>();
        foreach(var name in owner.Containers)
        {
            try
            {
                var inspect=await dependencies.Docker(["container","inspect",name]).ConfigureAwait(false);
                if(Missing(inspect))continue;
                if(inspect.ExitCode!=0)throw new IOException("Docker owner inspection failed; receipt retained.");
                using var json=JsonDocument.Parse(inspect.Output);
                var labels=json.RootElement[0].GetProperty("Config").GetProperty("Labels");
                if(!Matches(labels,ManagedLabel,"v1") || !Matches(labels,"ifm.integration.run",owner.Run)
                    || !Matches(labels,"ifm.integration.owner",owner.Pid+":"+owner.Started))
                    throw new InvalidDataException("Container ownership labels do not match; no foreign container was removed.");
                var removed=await dependencies.Docker(["rm","--force","--volumes",name]).ConfigureAwait(false);
                var after=await dependencies.Docker(["container","inspect",name]).ConfigureAwait(false);
                if(!Missing(after))throw new IOException($"Owned test container cleanup failed (exit={removed.ExitCode}); receipt retained.");
            }
            catch(Exception error){failures.Add(error);}
        }
        if(failures.Count>0)throw new AggregateException("Disposable test cleanup is incomplete.",failures);
    }
    static bool Matches(JsonElement labels,string name,string expected)=>labels.TryGetProperty(name,out var value)&&value.GetString()==expected;
    static bool Missing(CommandResult result)=>result.ExitCode!=0 && (result.Error.Contains("No such container",StringComparison.OrdinalIgnoreCase)
        ||result.Error.Contains("No such object",StringComparison.OrdinalIgnoreCase));

    /// <summary>Removes verified owned resources; failed cleanup remains recorded for the next run.</summary>
    public async ValueTask DisposeAsync()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        try
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var admission=await LockAsync(Path.Combine(dependencies.Directory,"admission.lock"),deadline.Token).ConfigureAwait(false);
            owner=owner with{Released=true};WriteOwner(receipt,owner);
            await CleanupAsync(dependencies,owner).ConfigureAwait(false);
            File.Delete(receipt);
        }
        finally{foreach(var file in slots)file.Dispose();}
    }

    static bool IsOriginalProcessAbsent(int pid,long started)
    {
        try {using var process=Process.GetProcessById(pid);return process.HasExited||process.StartTime.ToUniversalTime().Ticks!=started;}
        catch(ArgumentException){return true;}
        catch(Exception error) when(error is InvalidOperationException or System.ComponentModel.Win32Exception){return false;}
    }
    static void WriteOwner(string path,Owner value)
    {
        var temporary=path+".tmp";
        using(var stream=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.None))
        {JsonSerializer.Serialize(stream,value);stream.Flush(flushToDisk:true);}
        File.Move(temporary,path,overwrite:true);
    }
    internal static ProcessStartInfo GuardianStart(string mode,string value)
    {
        Directory.CreateDirectory(DefaultDirectory);
        var configuration=Path.Combine(DefaultDirectory,"guardian-net11.runtimeconfig.json");
        if(!File.Exists(configuration))
        {
            var temporary=configuration+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary,"{\"runtimeOptions\":{\"tfm\":\"net11.0\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"11.0.0\"},\"rollForward\":\"LatestPatch\"}}");
            try{File.Move(temporary,configuration);}catch(IOException) when(File.Exists(configuration)){File.Delete(temporary);}
        }
        var start=new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")??"dotnet")
        {UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{"exec","--runtimeconfig",configuration,typeof(TestContainerLease).Assembly.Location,mode,value})start.ArgumentList.Add(arg);
        return start;
    }
    static async Task StartGuardianAsync(string path,string guardianToken,CancellationToken token)
    {
        using var process=Process.Start(GuardianStart("--watch-test-owner",path))??throw new IOException("Test owner guardian did not start.");
        var ready=path+"."+guardianToken+".guardian-ready";var deadline=DateTime.UtcNow.AddSeconds(15);
        while(!File.Exists(ready))
        {
            if(process.HasExited||DateTime.UtcNow>=deadline)throw new IOException("Test owner guardian failed its readiness handshake.");
            await Task.Delay(50,token).ConfigureAwait(false);
        }
    }
    internal static async Task<int> RunGuardianAsync(string path)
    {
        if(Path.GetDirectoryName(Path.GetFullPath(path))!=Path.GetFullPath(DefaultDirectory))return 2;
        string? ready=null;
        try
        {
            var record=JsonSerializer.Deserialize<Owner>(await File.ReadAllTextAsync(path).ConfigureAwait(false))!;
            if(record.Machine!=Environment.MachineName||Path.GetFileName(path)!=record.Run+".json")return 2;
            ready=path+"."+record.GuardianToken+".guardian-ready";
            File.WriteAllText(ready,Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            while(File.Exists(path) && !IsOriginalProcessAbsent(record.Pid,record.Started))
            {
                await Task.Delay(500).ConfigureAwait(false);
                if(File.Exists(path))
                {
                    using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(JsonSerializer.Deserialize<Owner>(input) is {Released:true})break;
                }
            }
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var admission=await LockAsync(Path.Combine(DefaultDirectory,"admission.lock"),timeout.Token).ConfigureAwait(false);
            await ReapAsync(new(DefaultDirectory,ExecuteDockerAsync,IsOriginalProcessAbsent)).ConfigureAwait(false);
            return 0;
        }
        catch(Exception error){await File.WriteAllTextAsync(path+".guardian-error",error.ToString()).ConfigureAwait(false);return 1;}
        finally{if(ready is not null)File.Delete(ready);}
    }
    internal static async Task<CommandResult> ExecuteDockerAsync(IReadOnlyList<string> arguments)
    {
        var start=new ProcessStartInfo("docker"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var argument in arguments)start.ArgumentList.Add(argument);
        using var process=Process.Start(start)??throw new IOException("Docker could not start.");
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3)).ConfigureAwait(false);}
        catch{if(!process.HasExited)process.Kill(entireProcessTree:true);throw;}
        return new(process.ExitCode,await output.ConfigureAwait(false),await error.ConfigureAwait(false));
    }
}
