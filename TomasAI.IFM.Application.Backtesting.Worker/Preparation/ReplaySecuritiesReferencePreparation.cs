using System.Security.Cryptography;
using System.Text;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Publishes the same genuine native ES reference into the ordinary
/// Securities command/projection owner used by strategy admission. No current
/// Development reference or financial record is copied or overwritten.</summary>
public sealed class ReplaySecuritiesReferencePreparation(IMarketDataApi market, ISecuritiesDbReadContext securities,
    IActorService actors, ReplayTimeProvider clock, ReplayCausalBarrier barrier, string? contractId = null) : IApplicationStartupPreparation
{
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("BACKTEST.SECURITIES.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        // Authority publication precedes the normal rollover activity. Read the authenticated
        // source identity directly; do not invent OnTheRun flags merely to bootstrap it.
        var contract = contractId is not null
            ? await market.GetFuturesContractAsync(contractId).WaitAsync(token).ConfigureAwait(false)
            : market.TryGetOnTheRunFuturesContract("ES", out var current) ? current : null;
        if (contract is null || contractId is not null && contract.ContractId != contractId || contract.Symbol != "ES"
            || contract.MultiplierValue != 50 || contract.Multiplier != "50" || contract.TickSize != .25m
            || contract.Currency != "USD" || contract.Dataset != "GLBX.MDP3" || contract.SchemaVersion < 1
            || contract.DefinitionDigest is not { Length: 64 } || string.IsNullOrWhiteSpace(contract.EvidenceId)
            || contract.DefinitionTimestampUtc is not { } defined || defined > clock.GetUtcNow()
            || contract.LastTradeDate <= context.ValueDate)
            throw new InvalidOperationException("BACKTEST.SECURITIES.GENUINE_ES_REFERENCE_REQUIRED");
        var hash = ReferenceHash(contract);
        var existing = await securities.GetFuturesContractAsync(contract.ContractId, token).ConfigureAwait(false);
        if (existing is null)
        {
            // This command owns immutable reference publication. The rollover
            // set and on-the-run flags belong to the ordinary rollover owner.
            var command = new AddFuturesContractCommand(contract with { OnTheRun = false, Rollover = false }, false)
            {
                CommandId = new(SHA256.HashData(Encoding.UTF8.GetBytes($"backtesting-securities/{clock.ClockDomainId}/{hash}")).AsSpan(0, 16)),
                EntityId = contract.Id, PostEvents = true, ErrorCode = AddFuturesContractCommand.ErrorId,
                Subject = new(ActorType.Command, AddFuturesContractCommand.Actor, AddFuturesContractCommand.Verb, contract.Id.Format())
            };
            // One physical supervision budget covers both command acceptance and projection.
            // Starting it after awaiting the command leaves startup unbounded if a reply stalls.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(30));
            var accepted = await actors.RequestAsync<AddFuturesContractCommand, FuturesContractId>(command, deadline.Token)
                .AsTask().WaitAsync(deadline.Token).ConfigureAwait(false);
            if (!accepted.Success) throw new InvalidOperationException("BACKTEST.SECURITIES.REFERENCE_REJECTED:" + accepted.ErrorMessage);
            while ((existing = await securities.GetFuturesContractAsync(contract.ContractId, deadline.Token).ConfigureAwait(false)) is null)
                await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, deadline.Token).ConfigureAwait(false);
        }
        if (ReferenceHash(existing) != hash)
            throw new InvalidDataException("BACKTEST.SECURITIES.RETAINED_REFERENCE_MISMATCH");
    }
    // Rollover flags have their own owner. All reference economics and original
    // definition/evidence fields must survive the normal projection unchanged.
    static string ReferenceHash(FuturesContractV3ReadModel value) => Convert.ToHexStringLower(SHA256.HashData(
        MessagePackSerializer.Serialize(value with { OnTheRun = false, Rollover = false })));
}
