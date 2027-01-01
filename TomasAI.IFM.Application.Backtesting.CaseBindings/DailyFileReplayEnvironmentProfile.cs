namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>Exact destinations implemented by the unchanged normal Backtesting host/transport. This does not provision or admit them.</summary>
public static class DailyFileReplayEnvironmentProfile
{
    public const string ProfileId="DailyFutures.FileReplay.Environment.v1";
    public const string OwnedLoopbackProfileId="DailyFutures.FileReplay.OwnedLoopback.v1";
    public const string PostgresHost="127.0.0.1";
    public const int PostgresPort=15432;
    public const string NatsUrl="nats://127.0.0.1:14222";
    public const string ScyllaSelection="NotSelected.FileReplay";
    public static RuntimeBindingTargets Require(RuntimeBindingRequest request)
    {
        var targets=request.Validate();
        if(request.EndpointProfile is null)
        {
        if(request.PostgresHost!=PostgresHost||request.PostgresPort!=PostgresPort||request.NatsUrl!=NatsUrl)
            RuntimeBindingRequest.Fail("BIND.UNIMPLEMENTED_ENDPOINT","The selected normal host supports only its exact dedicated PG15432/NATS14222 endpoint profile; no alternate endpoint threading is implemented.");
        }
        else if(request.EndpointProfile!=OwnedLoopbackProfileId||request.PostgresHost!=PostgresHost||
            request.PostgresPort is <1024 or 5432||!Uri.TryCreate(request.NatsUrl,UriKind.Absolute,out var endpoint)||
            endpoint.Host!=PostgresHost||endpoint.Port is <1024 or 4222||endpoint.Port==request.PostgresPort)
            RuntimeBindingRequest.Fail("BIND.OWNED_LOOPBACK_ENDPOINT","The explicit owned-loopback profile requires separate unprivileged loopback PostgreSQL/NATS ports and excludes development endpoints.");
        return targets;
    }
}
