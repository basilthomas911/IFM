using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Physical result/deadline ownership, separate from original source time.</summary>
public interface IEsDailySnapshotPhysicalClock
{
    string PhysicalClockDomain { get; }
    long PhysicalNowNs();
    EsDailyClockMapping Mapping { get; }
}

public sealed class EsDailySnapshotPhysicalClock(TimeProvider time) : IEsDailySnapshotPhysicalClock
{
    public string PhysicalClockDomain => "UTC.Physical";
    public long PhysicalNowNs() => checked((time.GetUtcNow().UtcTicks - DateTime.UnixEpoch.Ticks) * 100);
    public EsDailyClockMapping Mapping => IdentityMapping(PhysicalClockDomain);
    public static EsDailyClockMapping IdentityMapping(string physicalDomain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(physicalDomain);
        if (physicalDomain == "UTC") throw new ArgumentException("Physical and source clock domains must be distinct.");
        EsDailyNumber N(string value, string unit) => new(EsDailyNumericType.Int64, unit, "UtcIdentityClock.v1", ExactText: value);
        return new("UtcIdentityClock.v1", "1", "UTC", "UTC", physicalDomain,
            N("0", "ns"), N("0", "ns"), N("1", "ratio"), N("1", "ratio"));
    }
}
