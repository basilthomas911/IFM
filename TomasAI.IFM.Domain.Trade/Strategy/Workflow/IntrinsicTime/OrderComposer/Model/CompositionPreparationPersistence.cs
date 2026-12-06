using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Framework.Serialization;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;

/// <summary>Stores the exact accepted capture in the workflow's source transaction, outside resident calculations.</summary>
internal static class CompositionPreparationPersistence
{
    internal static async Task SaveAsync(IEnlistedPostgresTransaction transaction,
        AcceptOrderCompositionPreparationCommand command, CancellationToken token)
    {
        var acceptedPayload = command.PreparedMarketPayload is { Length: > 0 } supplied
            ? supplied.ToArray() : throw new InvalidDataException("Accepted composition preparation payload is unavailable.");
        var prepared = MessagePackBinarySerializer.Shared.Deserialize<CompositionPreparation>(acceptedPayload)
            ?? throw new InvalidDataException("Accepted composition preparation payload is unavailable.");
        CompositionPreparationService.Validate(prepared);
        if (prepared.Key.WorkflowId != command.WorkflowId.Value
            || CompositionPreparationAcceptance.Reference(prepared) != command.Evidence)
            throw new InvalidDataException("Accepted composition preparation differs from its evidence reference.");

        await transaction.ExecuteAsync("""
            INSERT INTO market_data.composition_preparation(workflow_id,input_revision,payload)
            VALUES($1,$2,$3) ON CONFLICT (workflow_id,input_revision) DO NOTHING;
            """, [prepared.Key.WorkflowId, prepared.Key.InputRevision, acceptedPayload], token).ConfigureAwait(false);
        var payload = await transaction.ScalarAsync("""
            SELECT payload FROM market_data.composition_preparation WHERE workflow_id=$1 AND input_revision=$2;
            """, [prepared.Key.WorkflowId, prepared.Key.InputRevision], token).ConfigureAwait(false);
        var stored = payload is byte[] bytes ? MessagePackBinarySerializer.Shared.Deserialize<CompositionPreparation>(bytes) : null;
        if (stored is null || stored.Key != prepared.Key || stored.Digest != prepared.Digest)
            throw new InvalidDataException("Accepted composition preparation conflicts with immutable stored evidence.");
        CompositionPreparationService.Validate(stored);
    }
}
