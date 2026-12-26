using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace Ifm.SnapshotNormalQualificationTests;

public sealed class BoundaryTests
{
    [Fact]
    public async Task PoisonHostedFactoriesAreNeverConstructedEvenWhenTheyWouldBeDeferredByNormalStartup()
    {
        var constructed = 0;
        var services = new ServiceCollection();
        services.AddSingleton<IHostedService>(_ => { ++constructed; throw new InvalidOperationException("host was resolved"); });
        using var injector = new Container();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        Assert.Single(boundary.Deferred);
        await using (boundary.Build(services)) { }
        Assert.Equal(0, constructed);
    }

    [Fact]
    public void MicrosoftFinancialFactoryIsDeniedBeforeItCanInstantiateABroker()
    {
        var constructed = 0;
        var services = new ServiceCollection();
        services.AddSingleton<ITradeBroker>(_ => { ++constructed; throw new InvalidOperationException("broker was resolved"); });
        using var injector = new Container();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        using var provider = services.BuildServiceProvider();
        var error = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ITradeBroker>());
        Assert.Contains("RESOLUTION_DENIED", error.Message);
        Assert.Equal(0, constructed);
        Assert.Equal(typeof(ITradeBroker).FullName, Assert.Single(boundary.Denied));
    }

    [Fact]
    public void SimpleInjectorFinancialFactoryIsDeniedBeforeCallingTheFactory()
    {
        var constructed = 0;
        using var injector = new Container();
        injector.Options.EnableAutoVerification = false;
        injector.RegisterSingleton<ITradeBroker>(() => { ++constructed; throw new InvalidOperationException("broker was resolved"); });
        var boundary = NormalQualificationBoundary.Install(new ServiceCollection(), injector);
        var error = Assert.Throws<ActivationException>(() => injector.GetInstance<ITradeBroker>());
        Assert.True(error.ToString().Contains("RESOLUTION_DENIED", StringComparison.Ordinal), error.ToString());
        Assert.Equal(0, constructed);
        Assert.Single(boundary.Denied);
    }

    [Fact]
    public void ReintroducingAnExecutorAfterInstallingTheBoundaryFailsBeforeProviderConstruction()
    {
        var services = new ServiceCollection();
        using var injector = new Container();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        services.AddSingleton<ITradeBroker>(_ => throw new InvalidOperationException("must never construct"));
        Assert.Contains("REGISTRATIONS_CHANGED", Assert.Throws<InvalidOperationException>(() => boundary.Build(services)).Message);
    }

    [Fact]
    public void ReintroducingAHostAfterInstallingTheBoundaryFailsBeforeProviderConstruction()
    {
        var services = new ServiceCollection();
        using var injector = new Container();
        var boundary = NormalQualificationBoundary.Install(services, injector);
        services.AddSingleton<IHostedService>(_ => throw new InvalidOperationException("must never construct"));
        Assert.Contains("HOST_SERVICE_REINTRODUCED", Assert.Throws<InvalidOperationException>(() => boundary.Build(services)).Message);
    }

    [Fact]
    public void PreviouslyUsedSimpleInjectorCannotBeRetroactivelyFenced()
    {
        using var injector = new Container();
        var marker = new Marker();
        injector.RegisterInstance(marker);
        Assert.Same(marker, injector.GetInstance<Marker>());
        Assert.Contains("ALREADY_USED", Assert.Throws<InvalidOperationException>(() =>
            NormalQualificationBoundary.Install(new ServiceCollection(), injector)).Message);
    }

    public sealed class Marker;
}
