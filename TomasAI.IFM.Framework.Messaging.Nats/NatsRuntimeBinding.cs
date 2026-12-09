using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

static class NatsRuntimeBinding
{
    internal static NatsConnectionManager Connection(object options, NatsConnectionManager? supplied)
    {
        if (options is not INatsRuntimeBinding binding) return supplied ?? new NatsConnectionManager();
        var selected = binding.ConnectionManager ?? throw new InvalidOperationException("NATS runtime binding has no connection owner.");
        if (supplied is not null && !ReferenceEquals(supplied, selected))
            throw new InvalidOperationException("NATS runtime binding cannot be replaced by another connection owner.");
        return selected;
    }

    internal static bool OwnsConnection(object options, NatsConnectionManager? supplied)
        => supplied is null && options is not INatsRuntimeBinding;

    internal static TimeProvider Clock(object options, TimeProvider? supplied)
    {
        if (options is not INatsRuntimeBinding binding) return supplied ?? TimeProvider.System;
        var selected = binding.BusinessClock ?? throw new InvalidOperationException("NATS runtime binding has no business clock.");
        if (supplied is not null && !ReferenceEquals(supplied, selected))
            throw new InvalidOperationException("NATS runtime binding cannot be replaced by another business clock.");
        return selected;
    }
}
