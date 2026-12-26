using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;

namespace Ifm.SnapshotNormalQualificationTests;

public sealed class ExternalResolutionTests
{
    [Fact]
    public void DistributedCacheFactoryCannotConnectFromTheNonexecutingRole()
    {
        var constructed = 0;
        var services = new ServiceCollection();
        services.AddSingleton<IDistributedCache>(_ => { ++constructed; throw new InvalidOperationException("would connect"); });
        using var injector = new Container();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        using var provider = services.BuildServiceProvider();
        Assert.Contains("RESOLUTION_DENIED", Assert.Throws<InvalidOperationException>(() =>
            provider.GetRequiredService<IDistributedCache>()).Message);
        Assert.Equal(0, constructed);
        Assert.Single(boundary.Denied);
    }

    [Fact]
    public async Task BuildingTheRestrictedFacadeSealsSimpleInjectorAgainstLaterExecutorOverrides()
    {
        using var injector = new Container();
        var services = new ServiceCollection();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        await using var facade = boundary.Build(services);
        Assert.True(injector.IsLocked);
        Assert.Throws<InvalidOperationException>(() => injector.RegisterInstance(new Marker()));
    }

    [Fact]
    public void InjectorChangesBetweenInstallAndBuildAreRejectedBeforeAnyResolution()
    {
        using var injector = new Container();
        var services = new ServiceCollection();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        injector.RegisterInstance(new Marker());
        Assert.Contains("INJECTOR_REGISTRATIONS_CHANGED", Assert.Throws<InvalidOperationException>(() => boundary.Build(services)).Message);
    }

    public sealed class Marker;
}
