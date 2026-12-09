using MessagePack;
namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

public enum AssignedEsDailyBundleFailure
{
    None=0,AssignmentOwnerUnavailable=1,ParameterOwnerUnavailable=2,ExactPublicationMissing=3,AssignedOwnershipMismatch=4
}
/// <summary>Fresh owning response; no assignment audit history or retained publication cache.</summary>
[MessagePackObject]
public sealed record AssignedEsDailyPublicationBundle(
    [property:Key(0)] ParameterAssignmentRevision? Assignment,
    [property:Key(1)] ParameterSetVersion? Root,
    [property:Key(2)] ParameterSetVersion[] Children,
    [property:Key(3)] AssignedEsDailyBundleFailure Failure=AssignedEsDailyBundleFailure.None);

/// <summary>Bounded current assignment relationship and exact enabled root, hydrated by its owning database.</summary>
[MessagePackObject]
public sealed record AssignedParameterRootRead(
    [property:Key(0)] ParameterAssignmentRevision? Assignment,
    [property:Key(1)] ParameterSetVersion? Root,
    [property:Key(2)] bool RootUnavailable=false);
