using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.EventServices;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Observes normal successful display publications; all inherited actor producer behavior is unchanged.</summary>
public sealed class ReplayObservedStatusConsoleProducer(INatsProducerOptions options, ILogger<StatusConsoleEventProducer> logger,
    NatsConnectionManager connection, HarnessRunScope owner, HarnessPublicationHistory<StatusConsoleLoggedEvent> history)
    : StatusConsoleEventProducer(options, logger, connection), IStatusConsoleEventProducer
{
    public new async ValueTask PublishConsoleAsync(StatusConsoleLoggedEvent message)
    {
        await base.PublishConsoleAsync(message).ConfigureAwait(false);
        history.Append(owner, message.Id, message);
    }
}
