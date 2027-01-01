using System.Reflection;
using System.Runtime.ExceptionServices;
using NATS.Client.Core;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace Ifm.SnapshotFinancialRamRecoveryHost;

/// <summary>Only the two existing isolated endpoint pairs, with exact run-bound authentication.
/// This selects no accounts, creates no resources and cannot target Development messaging.</summary>
public sealed record RamRetainedTransportProfile(int PostgresPort,string NatsUrl,string Principal)
{
    public static RamRetainedTransportProfile Require(IReadOnlyDictionary<string,string?> configuration,Guid runId)
    {
        if(runId==Guid.Empty||!configuration.TryGetValue("Storage:PostgresConnection",out var connection)||string.IsNullOrWhiteSpace(connection))
            throw new InvalidDataException("RECOVERY.RAM.ORIGINAL_POSTGRES_REQUIRED");
        var pg=new NpgsqlConnectionStringBuilder(connection);
        configuration.TryGetValue("IFM_TEST_NATS_URL",out var url);
        var expected="ifm_ram_"+runId.ToString("N");
        if(pg.Host is not("127.0.0.1"or"localhost")||pg.Database!=expected||
            !((pg.Port==15432&&url==BacktestingNatsOptions.DedicatedUrl)||
              (pg.Port==64082&&url==BacktestingNatsOptions.IsolatedQualificationUrl)))
            throw new InvalidDataException("RECOVERY.RAM.ORIGINAL_ISOLATED_DESTINATIONS_REQUIRED");
        if(!configuration.TryGetValue("Nats:Username",out var username)||username!=expected||
            !configuration.TryGetValue("Nats:Password",out var password)||string.IsNullOrWhiteSpace(password))
            throw new InvalidDataException("RECOVERY.RAM.ORIGINAL_RUNTIME_IDENTITY_REQUIRED");
        BacktestingNatsOptions.RequireDedicatedUrl(url);
        return new(pg.Port,url!,username);
    }

    // The package must contain its already-qualified effect-interception overlay. Reflection
    // preserves the normal messaging assembly's build graph; absence never falls back to a raw socket.
    public static NatsOpts ApplyAuditProfile(NatsOpts options)
    {
        var type=typeof(NatsConnectionManager).Assembly.GetType("TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsAuditSocketProfile",false);
        var apply=type?.GetMethod("Apply",BindingFlags.Public|BindingFlags.Static,null,[typeof(NatsOpts)],null)
            ??throw new InvalidDataException("RECOVERY.RAM.QUALIFIED_SOCKET_PROFILE_REQUIRED");
        try{return apply.Invoke(null,[options]) as NatsOpts??throw new InvalidDataException("RECOVERY.RAM.SOCKET_PROFILE_OPTIONS_REQUIRED");}
        catch(TargetInvocationException error)when(error.InnerException is not null)
        {ExceptionDispatchInfo.Capture(error.InnerException).Throw();throw;}
    }
}
