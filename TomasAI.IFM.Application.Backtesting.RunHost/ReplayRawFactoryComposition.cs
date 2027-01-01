using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayRawFactoryComposition
{
    public static void Apply(IServiceCollection services,Container container,Func<IServiceProvider?> initializedServices,
        Func<ReplayRawFuturesArchiveReader> source,Func<ITradeTickQuoteDbReadContext>? preparedReads=null,
        Func<long>? evaluationCutoffNs=null)
    {
        var ordinary=services.Single(descriptor=>descriptor.ServiceType==typeof(IDbContextFactory));
        if(ordinary.Lifetime!=ServiceLifetime.Singleton||ordinary.ImplementationType!=typeof(DbContextFactory))
            throw new InvalidOperationException("HARNESS.RAW_FILE.NORMAL_DB_FACTORY_REGISTRATION_REQUIRED");
        services.AddSingleton<DbContextFactory>();services.RemoveAll<IDbContextFactory>();
        services.AddSingleton<IDbContextFactory>(provider=>
        {
            var fileStore=provider.GetService<FileArchiveRawStore>();
            Func<ITradeTickQuoteDbReadContext>? reads=preparedReads;
            if(reads is null&&fileStore is not null)
            {
                if(evaluationCutoffNs is null)
                    throw new InvalidOperationException("HARNESS.RAW_FILE.REPLAY_EVALUATION_CUTOFF_REQUIRED");
                var context=fileStore.CreateContext(evaluationCutoffNs,()=>source().CaptureRecordAdmission());
                reads=()=>context.DbReader;
            }
            return new ReplayArchiveRawDbContextFactory(provider.GetRequiredService<DbContextFactory>(),source,reads);
        });
        container.RegisterSingleton<IDbContextFactory>(()=>(initializedServices()
            ??throw new InvalidOperationException("Normal service-provider bridge is not initialized.")).GetRequiredService<IDbContextFactory>());
    }
}
