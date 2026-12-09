using NATS.Client.Core;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Framework.Messaging.Nats;

/// <summary>Additive, versioned creation metadata. Existing MessagePack payloads remain unchanged.</summary>
public static class MessageOriginHeaders
{
    /// <summary>Versioned header shared by actor and non-actor transports.</summary>
    public const string Header = "Ifm-Message-Origin-V1";
    public const string BinaryHeader = "Ifm-Message-Origin-V2";
    /// <summary>Optional replay-frame encoding; ordinary messages retain V2.</summary>
    public const string ReplayHeader = "Ifm-Message-Origin-V3";

    /// <summary>Adds known metadata without allocating headers for an unknown legacy origin.</summary>
    public static NatsHeaders? Add(NatsHeaders? headers, MessageOrigin? origin)
    {
        if (origin is null) return headers;
        headers ??= new NatsHeaders();
        headers.Remove(Header);
        headers.Remove(BinaryHeader);
        headers.Remove(ReplayHeader);
        headers[origin.ReplayFrameId.HasValue ? ReplayHeader : BinaryHeader] = MessageOriginBinary.Serialize(origin);
        return headers;
    }

    /// <summary>Reads strict metadata; absent legacy metadata remains absent.</summary>
    public static MessageOrigin? Read(NatsHeaders? headers)
    {
        if (headers is null) return null;
        if (headers.TryGetValue(ReplayHeader, out var replay))
        {
            if (replay.Count != 1 || headers.ContainsKey(BinaryHeader) || headers.ContainsKey(Header))
                throw new InvalidDataException("Duplicate or conflicting replay origin metadata.");
            var origin = MessageOriginBinary.Deserialize(replay.ToString());
            if (origin.ReplayFrameId is null || origin.ReplayMessageId is null) throw new InvalidDataException("Missing causal identity in V3 origin metadata.");
            return origin;
        }
        if (headers.TryGetValue(BinaryHeader, out var binary))
        {
            if (binary.Count != 1) throw new InvalidDataException("Duplicate V2 origin metadata.");
            var origin = MessageOriginBinary.Deserialize(binary.ToString());
            if (origin.ReplayFrameId.HasValue) throw new InvalidDataException("Replay origin requires the V3 header.");
            if (headers.TryGetValue(Header, out var legacy)
                && (legacy.Count != 1 || MessageOriginJson.Deserialize(legacy.ToString()) != origin))
                throw new InvalidDataException("Conflicting origin metadata versions.");
            return origin;
        }
        if (!headers.TryGetValue(Header, out var value)) return null;
        if (value.Count != 1 || value.ToString().Length > 2048)
            throw new InvalidDataException("Invalid message origin header.");
        return MessageOriginJson.Deserialize(value.ToString());
    }
}
