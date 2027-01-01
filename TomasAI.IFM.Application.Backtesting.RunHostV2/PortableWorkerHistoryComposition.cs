using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseCoverage.NormalBridge;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class PortableWorkerHistoryComposition
{
    public sealed record BoundHistory(int Version,string OriginalManifestSha256,string OwnedInputDirectory,Guid RunId,long Generation,PreparedHistoryInputBinding[] Bindings);
    public static void Apply(IServiceCollection services,ReplayTimeProvider clock,string? manifestPath)
    {
        var kernel=(WorkerV2Kernel)(WorkerEpochProtocolScope.Current??throw new InvalidOperationException("WORKER.V2.KERNEL_REQUIRED"));
        var pin=kernel.Invocation.PreparedHistoryPathBindings??throw new InvalidDataException("WORKER.V2.HISTORY_BINDINGS_REQUIRED");
        WorkerV2Files.Verify(pin);var binding=WorkerV2Files.ReadJson<BoundHistory>(pin.Path);
        if(binding.Version!=1||binding.RunId!=kernel.RunId||binding.Generation!=kernel.Generation||manifestPath is null||binding.Bindings.Length is <1 or >750)
            throw new InvalidDataException("WORKER.V2.HISTORY_BINDING_IDENTITY");
        var bytes=WorkerV2Files.Read(manifestPath,1048576);if(WorkerV2Files.Hash(bytes)!=binding.OriginalManifestSha256)throw new InvalidDataException("WORKER.V2.HISTORY_MANIFEST_PIN");
        WorkerV2Files.RequireSafePath(binding.OwnedInputDirectory);
        var dictionary=binding.Bindings.ToDictionary(x=>x.Sha256,StringComparer.Ordinal);
        foreach(var input in binding.Bindings)WorkerV2Files.Within(binding.OwnedInputDirectory,input.BoundPath);
        services.RemoveAll<IEsDailyArchiveImportReader>();
        services.AddSingleton<IEsDailyArchiveImportReader>(provider=>new EpochHistoryReader(new PortablePreparedHistoryArchiveReader(
            provider.GetRequiredService<EsDailyPreparedHistoryFixture>(),bytes,binding.OriginalManifestSha256,dictionary,binding.OwnedInputDirectory,
            provider.GetRequiredService<IMarketSessionCalendar>(),clock,provider.GetRequiredService<IHostEnvironment>(),
            provider.GetRequiredService<SimpleInjector.Container>().GetInstance<ITradeBroker>(),kernel.RunId,clock.WorkerGenerationId),kernel));
        // The ordinary host's AddSimpleInjector integration cross-wires this selected singleton. No second reader is constructed.
    }
    sealed class EpochHistoryReader(IEsDailyArchiveImportReader reader,IWorkerEpochProtocol protocol):IEsDailyArchiveImportReader
    {
        readonly HashSet<string> completed=new(StringComparer.Ordinal);
        long revision;
        public async Task<EsDailyArchiveImportResult> ReadAsync(ImportEsDailyArchiveSessionCommand command,CancellationToken token)
        {
            await protocol.RequireAsync(WorkerEpochEffect.PrepareHistory,token);
            var value=await reader.ReadAsync(command,token);
            await protocol.RequireAsync(WorkerEpochEffect.PrepareHistory,token);
            if(protocol is WorkerV2Kernel {PhysicalSupervision:{} physical})lock(completed)
            {
                // The selected reader verifies original bytes and only imports prepared features.
                // Duplicate calls do not manufacture progress or additional cache hits.
                if(completed.Count>=750&&!completed.Contains(command.EntryKey))throw new InvalidDataException("SUPERVISION.HISTORY_PROGRESS_BOUND");
                if(completed.Add(command.EntryKey)){physical.Owner.Metrics.RecordCache(true,0,0);physical.Owner.ObserveProgress("VerifiedHistoryEntry",++revision);}
            }
            return value;
        }
    }
}
