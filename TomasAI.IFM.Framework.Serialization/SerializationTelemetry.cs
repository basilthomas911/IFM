using System.Diagnostics;

namespace TomasAI.IFM.Framework.Serialization;

/// <summary>Optional serialization spans. Payloads and their contents are never trace tags.</summary>
public static class SerializationTelemetry
{
    /// <summary>Source listened to only when serialization diagnostics are requested.</summary>
    public static readonly ActivitySource Source = new("TomasAI.IFM.Serialization");
}
