using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
namespace TomasAI.IFM.Domain.Reference.ParameterSets.Query;

public static class GetParameterSetVersion
{
    extension(GetParameterSetVersionQuery query)
    {
        public async ValueTask<ParameterSetVersion?> ExecuteAsync(IParameterSetQueryContext context,
            ILogger<ParameterSetQueryActor> logger, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(logger);
            context.AccessPolicy.Demand(ParameterCapability.Read);
            token.ThrowIfCancellationRequested();
#pragma warning disable MA0015 // Stable query rejection protocol.
            if (query.Reference is not { SetId: var setId, Version: > 0 } reference || setId == Guid.Empty)
                throw new ArgumentException("PARAM.IDENTITY_INVALID");
#pragma warning restore MA0015
            var current = await context.ConfigurationDb.GetParameterSetVersionAsync(reference.SetId, reference.Version, token)
                .ConfigureAwait(false);
            // Return missing for ANY different hash/component/reference exactly as the old
            // StateAsync(...).Versions.SingleOrDefault(row => row.Reference == reference).
            // Draft/retired/future metadata is returned unchanged for the existing business validators.
            return current?.Reference == reference ? current : null;
        }
    }
}
