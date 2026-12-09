using NATS.Client.Core;
using System.Security.Cryptography;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

internal static class ReplayTransportAdmission
{
    internal static IReplayArrivalWork? Admit(object options, NatsHeaders? headers,
        ReadOnlySpan<byte> wire, ActorSubject source, IReadOnlyList<ActorSubject> destinations)
    {
        if ((options as INatsRuntimeBinding)?.ReplayWork is not { } work) return null;
        return work.AdmitPublication(global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Read(headers),
            source, Convert.ToHexStringLower(SHA256.HashData(wire)), destinations);
    }
}
