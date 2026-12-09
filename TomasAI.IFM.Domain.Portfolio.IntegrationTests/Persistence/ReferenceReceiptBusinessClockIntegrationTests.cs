using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Operations;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.ReferencePreparation.Function;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
using TomasAI.IFM.Domain.Portfolio.Shared.Preparation;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Actual Reference receipt creation and PostgreSQL persistence with the
/// production storage registration. No hosted API, broker, provider or orders.</summary>
[Collection("PortfolioFinancialDatabase"), Trait("Infrastructure", "SelfContained")]
public sealed class ReferenceReceiptBusinessClockIntegrationTests : IClassFixture<BacktestingFinancialStoreFixture>
{
    [Theory]
    [InlineData(0L, true)]
    [InlineData(1_200_000_000L, true)]
    [InlineData(1_200_000_001L, false)]
    [InlineData(-50_000_000L, true)]
    [InlineData(-50_000_001L, false)]
    public async Task Persisted_reference_receipt_uses_bound_historical_clock_and_original_expiry_bounds(long ageTicks, bool accepted)
    {
        var fixture = new PortfolioEventStoreFixture(false);
        var issued = new DateTimeOffset(2026, 11, 3, 23, 5, 0, TimeSpan.Zero);
        var clock = new MutableClock(issued);
        var request = ValidatePortfolioReferenceCommand.ForOwnerCommand(Guid.NewGuid()) with
        {
            Access = PortfolioAccessContext.Administrator("historical-reference-receipt-test"), ActivationAssignments = []
        };
        var receipt = await request.ExecuteAsync(Substitute.For<IReferenceQueryApi>(),
            new PortfolioOperationalGuard(new()), default, clock);
        Assert.Equal(issued.UtcDateTime, receipt.ReceivedOn);
        await fixture.EventSourceDb.SaveEventsAsync(request.StreamId, request.CommandId, [receipt], 0, default);

        var events = CreateFromProductionRegistration(fixture.EventSourceDb, clock);
        clock.Now = issued.AddTicks(ageTicks);
        if (accepted)
            await events.VerifyReferencePreparationAsync(request);
        else
            Assert.Contains("expired", (await Assert.ThrowsAsync<InvalidOperationException>(
                () => events.VerifyReferencePreparationAsync(request))).Message);

        // Neither a business-clock binding nor an unexpired receipt authorizes a
        // different input. The original event and its exact input hash remain mandatory.
        clock.Now = issued;
        await Assert.ThrowsAsync<InvalidOperationException>(() => events.VerifyReferencePreparationAsync(
            request with { OwnerCommandId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task Ordinary_system_clock_receipts_keep_the_live_registration_behavior()
    {
        var fixture = new PortfolioEventStoreFixture(false);
        var request = ValidatePortfolioReferenceCommand.ForOwnerCommand(Guid.NewGuid()) with
        {
            Access = PortfolioAccessContext.Administrator("ordinary-reference-receipt-test"), ActivationAssignments = []
        };
        var receipt = await request.ExecuteAsync(Substitute.For<IReferenceQueryApi>(),
            new PortfolioOperationalGuard(new()), default);
        await fixture.EventSourceDb.SaveEventsAsync(request.StreamId, request.CommandId, [receipt], 0, default);
        await CreateFromProductionRegistration(fixture.EventSourceDb, TimeProvider.System).VerifyReferencePreparationAsync(request);
        await new PortfolioEventStore(fixture.EventSourceDb).VerifyReferencePreparationAsync(request);
    }

    static IPortfolioEventStore CreateFromProductionRegistration(IEventSourceActorDbContext database, TimeProvider clock)
    {
        // Invoke registrations only, then resolve exactly the real factory under
        // test. No unrelated service, hosted worker or database factory is built.
        IServiceCollection registrations = new ServiceCollection();
        using var container = new Container();
        var register = typeof(CoreServiceRegistration).GetMethod("RegisterStorageServices", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Production storage registration was not found.");
        register.Invoke(null, [registrations, new ConfigurationManager(), NullLogger.Instance, null, container, true]);
        var factory = registrations.Single(value => value.ServiceType == typeof(IPortfolioEventStore)).ImplementationFactory
            ?? throw new InvalidOperationException("Production Portfolio event-store factory was not found.");
        using var services = new ServiceCollection().AddSingleton(database)
            .AddSingleton(Substitute.For<IPortfolioAuthorityFence>()).AddSingleton(clock).BuildServiceProvider();
        return (IPortfolioEventStore)factory(services);
    }

    sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
