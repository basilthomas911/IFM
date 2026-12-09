using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingSecuritiesReferencePreparationTests
{
    [Fact]
    public async Task ReferencePreparationAwaitsTheOwningProjectionAndNeverOverwritesAConflictingMultiplier()
    {
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(at, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier);
        var market = Substitute.For<IMarketDataApi>(); var database = Substitute.For<ISecuritiesDbReadContext>();
        var actors = Substitute.For<IActorService>();
        var native = new FuturesContractV3ReadModel("ES20261218", "Synthetic ES", "ES", "ESZ6", "FUT", "USD", "CME", "50", new(2026, 12, 18), true, false)
        { SchemaVersion = 1, Dataset = "GLBX.MDP3", PublisherId = 1, InstrumentId = 42, MultiplierValue = 50,
            TickSize = .25m, DefinitionDigest = new('a', 64), EvidenceId = "synthetic-native-evidence", DefinitionTimestampUtc = at.AddDays(-1) };
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call => { call[1] = native; return true; });
        FuturesContractV3ReadModel? stored = null; var afterAcceptance = 0;
        database.GetFuturesContractAsync(native.ContractId, Arg.Any<CancellationToken>()).Returns(_ =>
            Task.FromResult(stored is not null && ++afterAcceptance < 3 ? null : stored));
        actors.RequestAsync<AddFuturesContractCommand, FuturesContractId>(Arg.Any<AddFuturesContractCommand>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Assert.NotNull(clock.ReplayFrameId);
                var command = call.Arg<AddFuturesContractCommand>(); Assert.False(command.Overwrite); Assert.True(command.PostEvents);
                Assert.False(command.Contract.OnTheRun); Assert.False(command.Contract.Rollover);
                Assert.Empty(new FuturesContractValidationRules().Execute(command.Contract));
                stored = command.Contract;
                return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        var preparation = new ReplaySecuritiesReferencePreparation(market, database, actors, clock, barrier);
        var context = new ApplicationStartupContext(new(2026, 11, 4), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => preparation.PrepareAsync(context, default));
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (registry.EnterRoot(root))
        {
            await preparation.PrepareAsync(context, default);
            Assert.Equal(native with { OnTheRun = false, Rollover = false }, stored);
            await preparation.PrepareAsync(context, default);
            await actors.Received(1).RequestAsync<AddFuturesContractCommand, FuturesContractId>(Arg.Any<AddFuturesContractCommand>(), Arg.Any<CancellationToken>());
            stored = native with { Multiplier = "1", MultiplierValue = 1 };
            await Assert.ThrowsAsync<InvalidDataException>(() => preparation.PrepareAsync(context, default));
            stored = native with { DefinitionDigest = new('b', 64) };
            await Assert.ThrowsAsync<InvalidDataException>(() => preparation.PrepareAsync(context, default));
            stored = native with { TickSize = 1 };
            await Assert.ThrowsAsync<InvalidDataException>(() => preparation.PrepareAsync(context, default));
            await actors.Received(1).RequestAsync<AddFuturesContractCommand, FuturesContractId>(Arg.Any<AddFuturesContractCommand>(), Arg.Any<CancellationToken>());
        }
        root.CompleteAfterDurableEffectsRegistered();
    }
}
