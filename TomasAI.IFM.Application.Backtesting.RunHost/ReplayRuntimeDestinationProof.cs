using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayRuntimeDestinationProof
{
    public static async Task<object> VerifyAsync(ReplayApplicationSession session,string targetSha256,CancellationToken token)
    {
        var targets=session.Services.GetRequiredService<BacktestingRunTargets>();
        var settings=session.Services.GetRequiredService<IDbConnectionSettings>();
        if(!ReferenceEquals(settings,session.Services.GetRequiredService<SimpleInjector.Container>().GetInstance<IDbConnectionSettings>()))
            throw new InvalidOperationException("HARNESS.RUNTIME.CONTAINERS_HAVE_DIFFERENT_DB_SETTINGS");
        string[] names=["EventSourceActorDbConnection","ConfigurationDbConnection","MarketDataServiceDbConnection",
            "SystemAdminDbConnection","SequenceIdDbConnection","PortfolioDbConnection","MarketDataDbConnection",
            "ReferenceDbConnection","SecuritiesDbConnection","TradeDbConnection","TradePlanDbConnection","ScheduledTaskDbConnection"];
        foreach(var name in names)
        {
            var setting=settings[name]??throw new InvalidOperationException("HARNESS.RUNTIME.MISSING_DB_SETTING:"+name);
            var parsed=new NpgsqlConnectionStringBuilder(setting.ConnectionString);
            if(setting.ProviderName!="System.Data.Postgres"||parsed.Host!="127.0.0.1"||parsed.Port!=15432||parsed.Database!=targets.PostgresDatabase
                ||!string.IsNullOrEmpty(parsed.Password)||!string.IsNullOrEmpty(parsed.Username)&&parsed.Username!=targets.RuntimePrincipal)
                throw new InvalidOperationException("HARNESS.RUNTIME.DB_DESTINATION_NOT_OWNED:"+name);
        }
        using var credentials=JsonDocument.Parse(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY")
            ??throw new InvalidOperationException("HARNESS.RUNTIME.PG_CREDENTIALS_ABSENT"));
        if(credentials.RootElement.GetProperty("userid").GetString()!=targets.RuntimePrincipal)
            throw new InvalidOperationException("HARNESS.RUNTIME.PG_PRINCIPAL_NOT_OWNED");
        var connectionSettings=new NpgsqlConnectionStringBuilder(settings[names[0]].ConnectionString)
        {Username=targets.RuntimePrincipal,Password=credentials.RootElement.GetProperty("password").GetString(),Options="-c default_transaction_read_only=on"};
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(15));
        await using(var connection=new NpgsqlConnection(connectionSettings.ConnectionString))
        {
            await connection.OpenAsync(deadline.Token).ConfigureAwait(false);
            await using var query=new NpgsqlCommand("SELECT current_database(),current_user,shobj_description(oid,'pg_database') FROM pg_database WHERE datname=current_database()",connection);
            await using var row=await query.ExecuteReaderAsync(deadline.Token).ConfigureAwait(false);
            if(!await row.ReadAsync(deadline.Token).ConfigureAwait(false)||row.GetString(0)!=targets.PostgresDatabase||row.GetString(1)!=targets.RuntimePrincipal||row.IsDBNull(2))
                throw new InvalidOperationException("HARNESS.RUNTIME.ACTUAL_PG_IDENTITY_NOT_OWNED");
            using var owner=JsonDocument.Parse(row.GetString(2));
            if(owner.RootElement.GetProperty("RunId").GetGuid()!=targets.Identity.RunId||owner.RootElement.GetProperty("Generation").GetInt64()!=targets.Identity.Generation
                ||owner.RootElement.GetProperty("Instance").GetString()!=targets.InfrastructureInstance||owner.RootElement.GetProperty("TargetSha256").GetString()!=targetSha256)
                throw new InvalidOperationException("HARNESS.RUNTIME.ACTUAL_PG_OWNER_COMMENT_NOT_OWNED");
        }
        var manager=session.Services.GetRequiredService<NatsConnectionManager>();
        var producer=session.Services.GetRequiredService<INatsProducerOptions>();
        if(producer is not BacktestingNatsOptions binding||producer.Url!=BacktestingNatsOptions.DedicatedUrl
            ||!ReferenceEquals(((INatsRuntimeBinding)binding).ConnectionManager,manager)
            ||manager.AuthenticationPrincipal!=targets.RuntimePrincipal||manager.BoundEndpoint!=BacktestingNatsOptions.DedicatedUrl)
            throw new InvalidOperationException("HARNESS.RUNTIME.ACTUAL_NATS_DESTINATION_NOT_OWNED");
        if(await manager.ProbeAsync(deadline.Token).ConfigureAwait(false) is null)
            throw new InvalidOperationException("HARNESS.RUNTIME.NATS_CONNECTION_NOT_ESTABLISHED");
        // Independent portable-resource evidence maps the authenticated user to the named private account.
        // Check the real server process remains the same one whose authentication was qualified by the resource owner.
        var resourceReceiptPath=Path.Combine(Environment.CurrentDirectory,".artifacts/blocker-resolution/evidence/daily-startup-resource-receipt.json");
        using var resourceReceipt=JsonDocument.Parse(await File.ReadAllBytesAsync(resourceReceiptPath,deadline.Token).ConfigureAwait(false));
        var resource=resourceReceipt.RootElement;
        if(resource.GetProperty("RunId").GetGuid()!=targets.Identity.RunId||resource.GetProperty("Generation").GetInt64()!=targets.Identity.Generation
            ||resource.GetProperty("TargetSha256").GetString()!=targetSha256||resource.GetProperty("RuntimePrincipal").GetString()!=targets.RuntimePrincipal
            ||resource.GetProperty("NatsAccount").GetString()!=targets.NatsAccount||resource.GetProperty("NatsPort").GetInt32()!=14222)
            throw new InvalidOperationException("HARNESS.RUNTIME.NATS_ACCOUNT_RESOURCE_NOT_OWNED");
        using var server=System.Diagnostics.Process.GetProcessById(resource.GetProperty("NatsProcessId").GetInt32());
        if(server.HasExited||server.StartTime.ToUniversalTime()!=resource.GetProperty("NatsProcessStartTimeUtc").GetDateTimeOffset().UtcDateTime
            ||!string.Equals(Path.GetFullPath(server.MainModule!.FileName),Path.GetFullPath(resource.GetProperty("NatsExecutable").GetString()!),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("HARNESS.RUNTIME.NATS_SERVER_PROCESS_REPLACED");
        var configuration=session.Services.GetRequiredService<IConfiguration>();
        if(session.EmulatorStore is not IEmulatorLedgerFileEvidence ledgerFile
            ||Path.GetFullPath(ledgerFile.EffectivePath)!=Path.GetFullPath(Path.Combine(targets.MutableDirectory,"emulator-ledger.json"))
            ||session.Ledger.Snapshot().AccountAlias!=configuration["TradeBroker:Emulator:AccountAlias"]
            ||session.EmulatorStore.Load()?.AccountAlias!=session.Ledger.Snapshot().AccountAlias)
            throw new InvalidOperationException("HARNESS.RUNTIME.ACTUAL_LEDGER_OWNER_NOT_OWNED");
        return new {PostgresDatabase=targets.PostgresDatabase,ActualPrincipal=targets.RuntimePrincipal,PostgresSettings=names,
            PostgresProvider="System.Data.Postgres",Host="127.0.0.1",PostgresPort=15432,DatabaseOwnerTargetSha256=targetSha256,
            NatsEndpoint=manager.BoundEndpoint,NatsPrincipal=manager.AuthenticationPrincipal,NatsAccount=targets.NatsAccount,
            NatsServerProcessId=server.Id,AuthenticatedNatsPing=true,
            LedgerPath=ledgerFile.EffectivePath,LedgerAccount=session.Ledger.Snapshot().AccountAlias,
            CqlCredentialsPresent=Environment.GetEnvironmentVariable("SCYLLADB_BACKTEST_KEY") is not null};
    }
}
