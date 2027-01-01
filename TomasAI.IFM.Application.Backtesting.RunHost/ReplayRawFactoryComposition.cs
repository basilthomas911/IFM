using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayRawFactoryComposition
{
    public static void Apply(IServiceCollection services,Container container,Func<IServiceProvider?> initializedServices,
        Func<ReplayRawFuturesArchiveReader> source)
    {
        var ordinary=services.Single(descriptor=>descriptor.ServiceType==typeof(IDbContextFactory));
        if(ordinary.Lifetime!=ServiceLifetime.Singleton||ordinary.ImplementationType!=typeof(DbContextFactory))
            throw new InvalidOperationException("HARNESS.RAW_FILE.NORMAL_DB_FACTORY_REGISTRATION_REQUIRED");
        services.AddSingleton<DbContextFactory>();services.RemoveAll<IDbContextFactory>();
        services.AddSingleton<IDbContextFactory>(provider=>new ReplayArchiveRawDbContextFactory(provider.GetRequiredService<DbContextFactory>(),source));
        container.RegisterSingleton<IDbContextFactory>(()=>(initializedServices()
            ??throw new InvalidOperationException("Normal service-provider bridge is not initialized.")).GetRequiredService<IDbContextFactory>());
    }
}
