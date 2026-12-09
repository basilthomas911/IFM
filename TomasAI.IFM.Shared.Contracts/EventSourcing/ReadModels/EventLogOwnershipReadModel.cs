namespace TomasAI.IFM.Shared.EventSourcing.ViewModels;

/// <summary>An original event row and its nullable owning stream identity from one database read.</summary>
public sealed record EventLogOwnershipReadModel(EventLogReadModel Event, long? OwnerStreamId, string? OwnerStream);
