using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using NATS.Client.Core;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Ephemeral process/port/store owned solely by a focused component test. Never uses Docker or development ports.</summary>
internal sealed class OwnedComponentNatsServer:IAsyncDisposable
{
    readonly BacktestingChildProcessJob job=new();
    readonly Process process;
    readonly Task<string> stdout,stderr;
    public string Endpoint {get;private set;}="";
    public NatsAuthOpts? Authentication {get;}
    public string NativeEndpoint=>Authentication is null?Endpoint:new UriBuilder(Endpoint){UserName=Authentication.Username,Password=Authentication.Password}.Uri.AbsoluteUri;
    public int ProcessId=>process.Id;
    OwnedComponentNatsServer(string root,bool authenticated)
    {
        var executable=Environment.GetEnvironmentVariable("IFM_TEST_NATS_SERVER")!;
        var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var argument in new[]{"-a","127.0.0.1","-p","-1","--ports_file_dir",root,"-js","-sd",Path.Combine(root,"jetstream")})start.ArgumentList.Add(argument);
        if(authenticated)
        {
            Authentication=new(){Username="component",Password=Guid.NewGuid().ToString("N")};
            foreach(var argument in new[]{"--user",Authentication.Username,"--pass",Authentication.Password})start.ArgumentList.Add(argument!);
        }
        process=Process.Start(start)??throw new IOException("Isolated component broker failed to start.");
        try{job.Assign(process);}
        catch
        {
            // Only this freshly launched component process is eligible for fallback termination.
            try{if(!process.HasExited){process.Kill(entireProcessTree:true);process.WaitForExit(5000);}}
            finally{process.Dispose();job.Dispose();}
            throw;
        }
        stdout=process.StandardOutput.ReadToEndAsync();stderr=process.StandardError.ReadToEndAsync();
    }
    public static async Task<OwnedComponentNatsServer> StartAsync(string root,bool authenticated=false)
    {
        var owner=new OwnedComponentNatsServer(root,authenticated);
        try
        {
            using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while(true)
            {
                stop.Token.ThrowIfCancellationRequested();
                if(owner.process.HasExited)throw new IOException("Isolated component broker exited: "+await owner.stderr);
                var file=Directory.EnumerateFiles(root,"*.ports").FirstOrDefault();
                if(file is not null)
                {
                    try
                    {
                        using var json=JsonDocument.Parse(await File.ReadAllBytesAsync(file,stop.Token));
                        owner.Endpoint=json.RootElement.GetProperty("nats")[0].GetString()!;
                        var uri=new Uri(owner.Endpoint);if(uri.Host!="127.0.0.1"||uri.Port<=1024||uri.Port is 4222 or 14222)throw new InvalidDataException("Isolated broker endpoint escaped its component scope.");
                        return owner;
                    }
                    catch(JsonException){} // The newly created ports file can still be being written.
                }
                await Task.Delay(20,stop.Token);
            }
        }
        catch{await owner.DisposeAsync();throw;}
    }
    public async ValueTask DisposeAsync()
    {
        try{await job.TerminateAndJoinAsync(TimeSpan.FromSeconds(5));await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));await Task.WhenAll(stdout,stderr);}
        finally{job.Dispose();process.Dispose();}
    }
}
