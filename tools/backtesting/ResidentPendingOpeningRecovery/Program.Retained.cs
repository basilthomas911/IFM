using System.Diagnostics;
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

public sealed record RetainedR1Invocation(int Version,string ConnectionString,string ExpectedRole,string DatabaseMarker,
    string LedgerPath,string LedgerSha256,string OutputDirectory,string QualifiedMirrorResult,string QualifiedMirrorResultSha256,
    string OriginalHostLaunch,string OriginalHostLaunchSha256,string PhysicalExclusion,string PhysicalExclusionSha256,
    PendingOpeningCancellationInput Original,BacktestingNormalFinancialSettings Settings);

public static partial class Program
{
    // Deliberately one retained harness incident, not a product startup/crash-recovery facility.
    static readonly Guid RetainedRun=new("832d868a-c1f6-4ca0-b28e-fe2758f68e04");
    static async Task<int> RunRetainedAsync(string invocationPath,string invocationSha256)
    {
        byte[] Pin(string path,string sha){var b=File.ReadAllBytes(path);if(Convert.ToHexStringLower(SHA256.HashData(b))!=sha)
            throw new InvalidDataException("RETAINED_R1.PIN_CHANGED");return b;}
        var input=JsonSerializer.Deserialize<RetainedR1Invocation>(Pin(invocationPath,invocationSha256),Json)
            ??throw new InvalidDataException("Retained input required");
        var dsn=new NpgsqlConnectionStringBuilder(input.ConnectionString);
        if(input.Version!=1||input.Original.OriginalRunId!=RetainedRun||input.Original.Generation!=1||
           dsn.Database!="ifm_ram_"+RetainedRun.ToString("N")||dsn.Host!="127.0.0.1"||dsn.Port!=64082||
           !string.IsNullOrEmpty(dsn.Username)||!string.IsNullOrEmpty(dsn.Password)||
           input.ExpectedRole!="ifm_bt_resident37_577d7c710390"||
           !input.DatabaseMarker.EndsWith("|"+RetainedRun.ToString("N"),StringComparison.Ordinal)||
           Path.GetFullPath(input.LedgerPath)!=@"D:\IFM\Backtesting\ResidentRuntime-v1\ordinary-ui-launch-v2\financial-data\832d868ac1f64ca0b28efe2758f68e04\emulator-ledger.json"||
           !Path.IsPathFullyQualified(input.OutputDirectory)||Directory.Exists(input.OutputDirectory)||
           (File.GetAttributes(input.LedgerPath)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("RETAINED_R1.EXACT_OWNED_INCIDENT_REQUIRED");
        using var mirror=JsonDocument.Parse(Pin(input.QualifiedMirrorResult,input.QualifiedMirrorResultSha256));
        var qualified=mirror.RootElement;
        if(qualified.GetProperty("Contract").GetString()!="PendingOpeningMirrorProof.v1"||
           !qualified.GetProperty("Qualified").GetBoolean()||qualified.GetProperty("OriginalResourcesMutated").GetBoolean()||
           qualified.GetProperty("Result").GetProperty("Before").GetProperty("Orders")[0].GetProperty("Request")
             .GetProperty("OperationId").GetGuid()!=input.Original.OpeningOperationId)
            throw new InvalidDataException("RETAINED_R1.QUALIFIED_MATCHING_MIRROR_REQUIRED");
        using var host=JsonDocument.Parse(Pin(input.OriginalHostLaunch,input.OriginalHostLaunchSha256));
        var original=host.RootElement;var pid=original.GetProperty("ProcessId").GetInt32();
        var started=original.GetProperty("StartedUtc").GetDateTimeOffset().UtcTicks;
        var executable=original.GetProperty("Executable").GetString()!;var executableHash=original.GetProperty("ExecutableSha256").GetString()!;
        if(pid!=66556||started!=639340937947933446||!File.Exists(executable)||
           Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(executable)))!=executableHash)
            throw new InvalidDataException("RETAINED_R1.ORIGINAL_HOST_IDENTITY_REQUIRED");
        using var excluded=JsonDocument.Parse(Pin(input.PhysicalExclusion,input.PhysicalExclusionSha256));
        var proof=excluded.RootElement;
        if(proof.GetProperty("Contract").GetString()!="RAM.OriginalSubmittersExcluded.v1"||
           proof.GetProperty("OriginalRunId").GetGuid()!=RetainedRun||!proof.GetProperty("PhysicalExclusionComplete").GetBoolean()||
           proof.GetProperty("Originals").GetArrayLength()!=1)
            throw new InvalidDataException("RETAINED_R1.EXACT_PHYSICAL_EXCLUSION_REQUIRED");
        var process=proof.GetProperty("Originals")[0];
        if(process.GetProperty("ProcessId").GetInt32()!=pid||process.GetProperty("ProcessStartedUtcTicks").GetInt64()!=started||
           process.GetProperty("ExecutablePath").GetString()!=executable||process.GetProperty("ExecutableSha256").GetString()!=executableHash)
            throw new InvalidDataException("RETAINED_R1.EXCLUSION_IDENTITY_MISMATCH");
        try{using var live=Process.GetProcessById(pid);if(live.StartTime.ToUniversalTime().Ticks==started)
            throw new InvalidOperationException("RETAINED_R1.ORIGINAL_HOST_STILL_ALIVE");}catch(ArgumentException){}
        _=Pin(input.LedgerPath,input.LedgerSha256);
        Directory.CreateDirectory(input.OutputDirectory);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));var token=timeout.Token;
        async Task Evidence(string name,object value,CancellationToken ct)
        {await using var f=new FileStream(Path.Combine(input.OutputDirectory,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);
         await JsonSerializer.SerializeAsync(f,value,value.GetType(),Json,ct);await f.FlushAsync(ct);f.Flush(true);}
        try
        {
            PersistedEventIdentityCatalog.RegisterProductionClosure(typeof(EsDailyStandingGrantStore).Assembly);
            var clock=new ReplayTimeProvider(new DateTimeOffset(input.Original.BusinessUtc),new(RetainedRun,1));
            var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);work.RequireFrames();
            var root=barrier.BeginFrame(clock.Identity,1);using var frame=work.EnterRoot(root);
            var tx=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres(input.ConnectionString),timeProvider:clock);
            var observed=await tx.ExecuteReadOnlySnapshotAsync((db,ct)=>db.ScalarAsync(
                "SELECT current_database() || '|' || current_user || '|' || COALESCE(shobj_description(oid,'pg_database'),'') FROM pg_database WHERE datname=current_database()",[],ct),token);
            if((string?)observed!=dsn.Database+"|"+input.ExpectedRole+"|"+input.DatabaseMarker)
                throw new InvalidDataException("RETAINED_R1.EXACT_OWNED_DATABASE_MARKER_REQUIRED");
            // Exclusive file owner acquisition happens only after physical exclusion and all original pins.
            using var store=new FileEmulatorLedgerStore(input.LedgerPath);var s=input.Settings;var ec=new BacktestingEmulatorClock(clock);
            var scenario=ec.CreateScenario(s.Account,s.InitialCapitalUsd,s.CommissionPerContractSideUsd,s.MaximumQuoteAge,
                s.FuturesCashPolicy,s.IntradayFuturesMarginPerContractUsd,s.SlippageTicks,s.BrokerResponseLatency)with{CapitalPolicyVersion=s.CapitalPolicyVersion};
            var ledger=new EmulatorLedger(scenario,ec,store);
            var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),NullLogger.Instance,clock);
            var result=await PendingOpeningCancellation.RunAsync(input.Original,s,tx,clock,broker,Evidence,token);
            await Evidence("retained-r1-result.json",new{Contract="RetainedR1OpeningCancellationProof.v1",Qualified=true,
                OriginalRunId=RetainedRun,OriginalSubmitterExcluded=true,Result=result,StrategyReplay=false,
                OriginalFailedStrategyRunRemainsFailed=true,FullCrashRecoveryQualified=false},token);
            root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(token);return 0;
        }
        catch(Exception error){await Evidence("retained-r1-failure.json",new{Qualified=false,Failure=error.ToString(),
            ResourcesRetained=true,FullCrashRecoveryQualified=false},CancellationToken.None);return 2;}
    }
}
