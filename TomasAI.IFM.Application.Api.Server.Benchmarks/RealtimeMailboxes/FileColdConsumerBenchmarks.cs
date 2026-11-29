using BenchmarkDotNet.Attributes;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.RealtimeMailboxes;

namespace TomasAI.IFM.Application.Api.Server.Benchmarks.RealtimeMailboxes;

/// <summary>Measures all 3,000 previously unknown durable consumers and their first real deliveries.</summary>
[MemoryDiagnoser, ThreadingDiagnoser]
public class FileColdConsumerBenchmarks
{
    RealtimeLoadQualification.Runtime runtime = null!;
    RealtimeLoadQualification.Source[] sources = null!;

    [IterationSetup]
    public void Prepare()
    {
        if (Environment.GetEnvironmentVariable("IFM_TEST_REALTIME_NATS") != "nats://127.0.0.1:45222")
            throw new InvalidOperationException("Requires the dedicated disposable broker.");
        var root = Environment.GetEnvironmentVariable("IFM_RT_COLD_BENCH_ROOT")
            ?? throw new InvalidOperationException("Explicit cold benchmark artifact directory required.");
        runtime = new(RealtimeMailboxStorage.File, Path.Combine(root, "owners", Guid.NewGuid().ToString("N")), 4096);
        runtime.Start().GetAwaiter().GetResult();
        sources = runtime.Tape("cold", 1000, i => "cold-" + i);
    }

    [Benchmark]
    public Task<object> Create3000FileConsumersAndDeliver() => runtime.Phase("cold-1000-identities-3-recipients", sources);

    [IterationCleanup]
    public void VerifyAndStop() => runtime.DisposeVerifiedColdBenchmarkAsync().GetAwaiter().GetResult();
}

