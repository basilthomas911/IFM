using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;

namespace Ifm.ResidentPendingOpeningRecovery;

public sealed record MirrorInvocation(int Version,Guid MirrorId,string OriginalDatabase,string MirrorDatabase,
    string ExpectedRole,string ConnectionString,string LedgerSnapshot,string LedgerSha256,string MirrorRoot,
    PendingOpeningCancellationInput Original,BacktestingNormalFinancialSettings Settings);

/// <summary>Mirror qualification entry only. Original retained-run mutation deliberately has no CLI route.</summary>
public static partial class Program
{
    static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,WriteIndented=true};
    public static async Task<int> Main(string[] args)
    {
        if(args.Length==3&&args[0]=="--retained-r1")return await RunRetainedAsync(args[1],args[2]);
        if(args.Length!=3||args[0]!="--mirror")throw new ArgumentException("--mirror invocation.json sha256 only; original resources are unsupported");
        var bytes=File.ReadAllBytes(args[1]);
        if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=args[2])throw new InvalidDataException("MIRROR.INVOCATION_PIN_CHANGED");
        var input=JsonSerializer.Deserialize<MirrorInvocation>(bytes,Json)??throw new InvalidDataException("Mirror invocation required");
        var dsn=new NpgsqlConnectionStringBuilder(input.ConnectionString);
        if(input.Version!=1||input.MirrorId==Guid.Empty||input.OriginalDatabase!="ifm_ram_"+input.Original.OriginalRunId.ToString("N")||
           input.MirrorDatabase!="ifm_cancel_mirror_"+input.MirrorId.ToString("N")||dsn.Database!=input.MirrorDatabase||
           dsn.Host!="127.0.0.1"||dsn.Port!=64082||!string.IsNullOrEmpty(dsn.Username)||!string.IsNullOrEmpty(dsn.Password)||
           !input.ExpectedRole.StartsWith("ifm_bt_",StringComparison.Ordinal)||!Path.IsPathFullyQualified(input.MirrorRoot)||
           !Path.IsPathFullyQualified(input.LedgerSnapshot)||Directory.Exists(input.MirrorRoot)||
           Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(input.LedgerSnapshot)))!=input.LedgerSha256||
           (File.GetAttributes(input.LedgerSnapshot)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("MIRROR.EXACT_NEW_PRIVATE_TARGET_REQUIRED");
        Directory.CreateDirectory(input.MirrorRoot);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));var token=timeout.Token;
        async Task Evidence(string name,object value,CancellationToken ct)
        {var path=Path.Combine(input.MirrorRoot,name);await using var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
         await JsonSerializer.SerializeAsync(f,value,value.GetType(),Json,ct);await f.FlushAsync(ct);f.Flush(true);}
        try
        {
            PersistedEventIdentityCatalog.RegisterProductionClosure(typeof(EsDailyStandingGrantStore).Assembly);
            var clock=new ReplayTimeProvider(new DateTimeOffset(input.Original.BusinessUtc),new(input.Original.OriginalRunId,input.Original.Generation));
            var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);work.RequireFrames();
            var root=barrier.BeginFrame(clock.Identity,1);using var frame=work.EnterRoot(root);
            var connections=ApplicationStorageConnections.CreatePostgres(input.ConnectionString);
            var tx=new PostgresEventTransaction(connections,timeProvider:clock);
            var observed=await tx.ExecuteReadOnlySnapshotAsync((db,ct)=>db.ScalarAsync(
                "SELECT current_database() || '|' || current_user || '|' || COALESCE(shobj_description(oid,'pg_database'),'') FROM pg_database WHERE datname=current_database()",[],ct),token);
            if((string?)observed!=input.MirrorDatabase+"|"+input.ExpectedRole+"|IFM.PendingOpeningMirror/"+input.MirrorId.ToString("N"))
                throw new InvalidDataException("MIRROR.OWNED_DATABASE_MARKER_REQUIRED");
            var live=Path.Combine(input.MirrorRoot,"emulator-ledger.json");File.Copy(input.LedgerSnapshot,live,false);
            using var store=new FileEmulatorLedgerStore(live);var s=input.Settings;var emulatorClock=new BacktestingEmulatorClock(clock);
            var scenario=emulatorClock.CreateScenario(s.Account,s.InitialCapitalUsd,s.CommissionPerContractSideUsd,s.MaximumQuoteAge,
                s.FuturesCashPolicy,s.IntradayFuturesMarginPerContractUsd,s.SlippageTicks,s.BrokerResponseLatency)with{CapitalPolicyVersion=s.CapitalPolicyVersion};
            var ledger=new EmulatorLedger(scenario,emulatorClock,store);
            var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),NullLogger.Instance,clock);
            var result=await PendingOpeningCancellation.RunAsync(input.Original,input.Settings,tx,clock,broker,Evidence,token);
            await Evidence("mirror-result.json",new{Contract="PendingOpeningMirrorProof.v1",Qualified=true,input.MirrorId,
                OriginalResourcesMutated=false,Result=result,FullCrashRecoveryQualified=false},token);
            root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(token);
            Console.WriteLine("Mirror cancellation and normal financial retirement qualified; original resources unchanged.");return 0;
        }
        catch(Exception error)
        {await Evidence("mirror-failure.json",new{Contract="PendingOpeningMirrorFailure.v1",Qualified=false,Failure=error.ToString(),
            OriginalResourcesMutated=false,ResourcesRetained=true},CancellationToken.None);return 2;}
    }
}
