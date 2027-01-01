using MessagePack;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;

/// <summary>
/// Represents a command to generate an ITI (Intraday Trading Indicator) signal for a specified futures contract,
/// encapsulating all required parameters for signal generation and dispatch within a messaging infrastructure.
/// </summary>
/// <remarks>This command is typically used in distributed systems to request the generation of ITI signals based
/// on market data for futures contracts. It includes identifiers, value date, time period, timestamp, and relevant
/// price information. The command is designed for use with message-based workflows and supports serialization for
/// transport between services.</remarks>
[MessagePackObject(AllowPrivate = true)]
public record GenerateFuturesItiSignalCommand : ICommand<FuturesItiSignalEntityId>, TomasAI.IFM.Shared.EventModelActor.IMessageOriginOwner, ICommandRetryDefaultSuffix
{
    [IgnoreMember, System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public FuturesItiDeliveryOrigin StrategyDelivery { get; init; }
    // Keep every business and source-evidence field in retry identity. Historical
    // audits ended before keys 19..22 existed; absent fields mean only these defaults.
    ICommand ICommandRetryIdentity.ForRetryIdentity() => this;
    bool ICommandRetryDefaultSuffix.HasDefaultAppendedFields(int storedFieldCount, int currentFieldCount) => currentFieldCount == 23 && (storedFieldCount switch
    {
        19 => !SourceCaptureRequired && SourceEventId == Guid.Empty && MorningObservation is null && EsDailyInputs is null,
        20 => SourceEventId == Guid.Empty && MorningObservation is null && EsDailyInputs is null,
        21 => MorningObservation is null && EsDailyInputs is null,
        22 => EsDailyInputs is null,
        _ => false
    });

    [MessagePack.IgnoreMember]
    TomasAI.IFM.Shared.EventModelActor.MessageOriginSlot originSlot;
    [MessagePack.IgnoreMember]
    ref TomasAI.IFM.Shared.EventModelActor.MessageOriginSlot TomasAI.IFM.Shared.EventModelActor.IMessageOriginOwner.MessageOriginSlot => ref originSlot;
    /// <summary>Copies business fields while leaving nonserialized creation metadata unassociated.</summary>
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    protected GenerateFuturesItiSignalCommand(GenerateFuturesItiSignalCommand original)
    {
        StrategyDelivery = original.StrategyDelivery;
        DailyAtr = original.DailyAtr;
        MorningObservation = original.MorningObservation;
        EsDailyInputs = original.EsDailyInputs;
        RequireDailyAtr = original.RequireDailyAtr;
        SourceCursor = original.SourceCursor;
        SourceCaptureRequired = original.SourceCaptureRequired;
        SourceEventId = original.SourceEventId;
        InputsFrozen = original.InputsFrozen;
        InputUnavailableReason = original.InputUnavailableReason;
        VerifiedEpochStart = original.VerifiedEpochStart;
        ResidentAdmission = original.ResidentAdmission;
        JournalSequence = original.JournalSequence;
        JournalPayload = original.JournalPayload;
        ResidentBatch = original.ResidentBatch;
        CommandId = original.CommandId;
        Subject = original.Subject;
        PostEvents = original.PostEvents;
        EntityId = original.EntityId;
        ErrorCode = original.ErrorCode;
        RouteTo = original.RouteTo;
        ContractId = original.ContractId;
        ValueDate = original.ValueDate;
        TimePeriod = original.TimePeriod;
        Timestamp = original.Timestamp;
        FuturesPrice = original.FuturesPrice;
        VixFuturesPrice = original.VixFuturesPrice;
        TimeFrameStartValueDate = original.TimeFrameStartValueDate;
    }


    public const string Actor = "FuturesItiSignalCommand";
    public const string Verb = "GenerateFuturesItiSignal";
    public const int ErrorId = 20011;
    [Key(13)] public DailyItiAtrThreshold? DailyAtr { get; init; }
    [Key(14)] public bool RequireDailyAtr { get; init; }
    [Key(15)] public FuturesItiSourceCursor? SourceCursor { get; init; }
    [Key(16)] public bool InputsFrozen { get; init; }
    [Key(17)] public string? InputUnavailableReason { get; init; }
    [Key(18)] public bool VerifiedEpochStart { get; init; }
    [Key(19)] public bool SourceCaptureRequired { get; init; }
    [Key(20)] public Guid SourceEventId { get; init; }
    [Key(21)] public EsMorningFrozenObservation? MorningObservation { get; init; }
    [Key(22)] public EsDailyFrozenInputs? EsDailyInputs { get; init; }
    // Local capabilities never survive a network round trip or deserialization.
    [IgnoreMember] public object? ResidentAdmission { get; init; }
    [IgnoreMember] public long JournalSequence { get; init; }
    [IgnoreMember] public byte[]? JournalPayload { get; init; }
    [IgnoreMember] public GenerateFuturesItiSignalCommand[]? ResidentBatch { get; init; }

    // Base command members (keys 0..5)
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; }
    [Key(2)] public bool PostEvents { get; init; }
    [Key(3)] public FuturesItiSignalEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; }
    [Key(5)] public BoundedContextName RouteTo { get; init; }

    // Ignored / derived members
    [IgnoreMember] public string CommandName => GetType().Name;
    [IgnoreMember] public string StreamId => $"{Subject.StreamId}";
    [IgnoreMember] public string EventSource => $"{Actor}Actor";
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public instance model API used by consumers and reflection.")]
    [IgnoreMember] public DateTime OriginatedOn => global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public instance model API used by consumers and reflection.")]
    [IgnoreMember] public string OriginatedBy => $"{Environment.UserDomainName}\\{Environment.UserName}";

    /// <summary>The futures contract identifier (symbol root + month/year code).</summary>
    [Key(6)]
    public string ContractId { get; init; }

    /// <summary>The value date for which the signal is generated.</summary>
    [Key(7)]
    public DateOnly ValueDate { get; init; }

    [Key(8)]
    public TimeFrameType TimePeriod { get; init; }

    /// <summary>The timestamp of the source data used to generate the signal.</summary>
    [Key(9)]
    public DateTime Timestamp { get; init; }

    /// <summary>The latest futures price.</summary>
    [Key(10)]
    public double FuturesPrice { get; init; }

    [Key(11)]
    public double VixFuturesPrice { get; init; }

    /// <summary>The first observed trading value date for the target timeframe.</summary>
    [Key(12)]
    public DateOnly TimeFrameStartValueDate { get; init; }

    /// <summary>Parameterless constructor for MessagePack deserialization.</summary>
    public GenerateFuturesItiSignalCommand() { }

    /// <summary>
    /// Creates a command to generate an ITI signal with the specified parameters.
    /// </summary>
    public GenerateFuturesItiSignalCommand(
        string contractId,
        DateOnly valueDate,
        TimeFrameType timePeriod,
        DateTime timestamp,
        double futuresPrice,
        double vixFuturesPrice,
        DateOnly timeFrameStartValueDate = default)
    {
        ContractId = contractId ?? string.Empty;
        ValueDate = valueDate;
        TimePeriod = timePeriod;
        Timestamp = timestamp;
        FuturesPrice = futuresPrice;
        VixFuturesPrice = vixFuturesPrice;
        TimeFrameStartValueDate = timeFrameStartValueDate == default
            ? valueDate
            : timeFrameStartValueDate;

        EntityId = new(ContractId, TimeFrameStartValueDate, TimePeriod);
        ErrorCode = 20011;
    }

    // Optional explicit serialization constructor (keys must match property indices)
    [SerializationConstructor]
    public GenerateFuturesItiSignalCommand(
        Guid commandId,                              // Key(0)
        ActorSubject subject,                        // Key(1)
        bool postEvents,                             // Key(2)
        FuturesItiSignalEntityId entityId,           // Key(3)
        int errorCode,                               // Key(4)
        BoundedContextName routeTo,                  // Key(5)
        string contractId,                           // Key(6)
        DateOnly valueDate,                          // Key(7)
        TimeFrameType timePeriod,              // Key(8)
        DateTime timestamp,                          // Key(9)
        double futuresPrice,                         // Key(10)
        double vixFuturesPrice,                      // Key(11)
        DateOnly timeFrameStartValueDate             // Key(12)
    )
    {
        CommandId = commandId;
        Subject = subject;
        PostEvents = postEvents;
        EntityId = entityId;
        ErrorCode = errorCode;
        RouteTo = routeTo;

        ContractId = contractId;
        ValueDate = valueDate;
        TimePeriod = timePeriod;
        Timestamp = timestamp;
        FuturesPrice = futuresPrice;
        VixFuturesPrice = vixFuturesPrice;
        TimeFrameStartValueDate = timeFrameStartValueDate == default
            ? valueDate
            : timeFrameStartValueDate;
    }
}
