using System.Text.Json;

namespace TomasAI.IFM.IntegrationTesting;

internal static class Program
{
    static async Task<int> Main(string[] args)
    {
        if(args is ["--watch-test-owner",var receipt])return await TestContainerLease.RunGuardianAsync(receipt);
        // Deliberately isolated crash probe for the ownership regression. No
        // host ports, database connection or application service is opened.
        if(args is ["--test-owner-crash-probe",var run])
        {
            var name=$"ifm-owner-crash-probe-{run}";
            await using var lease=await TestContainerLease.AcquireAsync(run,[name],0);
            var result=await TestContainerLease.ExecuteDockerAsync(["run","--detach","--network","none","--name",name,
                ..lease.DockerLabels,"nats:2.12.0-alpine"]);
            if(result.ExitCode!=0)return 1;
            File.WriteAllText(Path.Combine(TestContainerLease.DefaultDirectory,run+".probe-ready"),JsonSerializer.Serialize(new{Container=name}));
            await Task.Delay(Timeout.InfiniteTimeSpan);
        }
        return 2;
    }
}
