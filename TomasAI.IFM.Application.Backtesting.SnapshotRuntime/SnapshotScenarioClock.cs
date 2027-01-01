using System.Globalization;
using System.Numerics;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotClockReceipt(long SourceNs,long ScenarioNs,long EqualTimeOrdinal,string MappingId,string ClockDomain);
/// <summary>Exact scenario ns retained separately; physical deadlines always use the supervisor's clock.</summary>
public sealed class SnapshotScenarioClock:TimeProvider,IReplayClockBinding
{
 readonly object gate=new();readonly EsDailyClockMapping mapping;readonly long sourceOrigin,scenarioOrigin,numerator,denominator;long currentSource,currentScenario,ordinal;bool observed;
 public SnapshotScenarioClock(EsDailyClockMapping mapping)
 {
  if(mapping.Version!="1"||string.IsNullOrWhiteSpace(mapping.MappingId)||string.IsNullOrWhiteSpace(mapping.SourceDomain)||string.IsNullOrWhiteSpace(mapping.ScenarioDomain)||string.IsNullOrWhiteSpace(mapping.PhysicalDomain)||mapping.PhysicalDomain==mapping.SourceDomain||mapping.PhysicalDomain==mapping.ScenarioDomain)throw new InvalidDataException("SNAPSHOT.CLOCK.DOMAIN_BINDING");
  sourceOrigin=Number(mapping.SourceOriginNs,"ns");scenarioOrigin=Number(mapping.ScenarioOriginNs,"ns");numerator=Number(mapping.SpeedNumerator,"ratio");denominator=Number(mapping.SpeedDenominator,"ratio");
  if(numerator<=0||denominator<=0)throw new InvalidDataException("SNAPSHOT.CLOCK.SPEED");this.mapping=mapping;currentSource=sourceOrigin;currentScenario=scenarioOrigin;
 }
 static long Number(EsDailyNumber n,string unit)=>n.Unit==unit&&n.NumericType==EsDailyNumericType.Int64&&n.BitsHex is null&&n.ExactText is not null&&global::System.Text.RegularExpressions.Regex.IsMatch(n.ExactText,"^(0|-?[1-9][0-9]*)$")&&long.TryParse(n.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var value)?value:throw new InvalidDataException("SNAPSHOT.CLOCK.EXACT_INTEGER_REQUIRED");
 public SnapshotClockReceipt Advance(long sourceNs,long equalTimeOrdinal)
 {
  lock(gate){if(sourceNs<sourceOrigin||sourceNs<currentSource||equalTimeOrdinal<0||observed&&sourceNs==currentSource&&equalTimeOrdinal<=ordinal)throw new InvalidDataException("SNAPSHOT.CLOCK.ORDER_REGRESSION_OR_REUSED_TIE");
   var scaled=((BigInteger)sourceNs-sourceOrigin)*numerator;var delta=BigInteger.DivRem(scaled,denominator,out var remainder);if(remainder!=0)throw new NotSupportedException("SNAPSHOT.CLOCK.SUBNANOSECOND_MAPPING_NOT_SUPPORTED");var mapped=(BigInteger)scenarioOrigin+delta;if(mapped<long.MinValue||mapped>long.MaxValue)throw new InvalidDataException("SNAPSHOT.CLOCK.OVERFLOW");
   currentSource=sourceNs;currentScenario=(long)mapped;ordinal=equalTimeOrdinal;observed=true;return new(sourceNs,currentScenario,ordinal,mapping.MappingId,mapping.ScenarioDomain);}
 }
 public void RequireFinancialIdentity(){if(!IsIdentityMapping)throw new NotSupportedException("SNAPSHOT.CLOCK.REBASED_FINANCIAL_MAPPING_NOT_QUALIFIED");}
 public bool IsIdentityMapping=>sourceOrigin==scenarioOrigin&&numerator==denominator;
 public EsDailyClockMapping Mapping=>mapping;
 public long ScenarioNs{get{lock(gate)return currentScenario;}}
 public TimeProvider BusinessClock=>this;
 public override DateTimeOffset GetUtcNow(){lock(gate)return DateTimeOffset.UnixEpoch.AddTicks(currentScenario/100-(currentScenario<0&&currentScenario%100!=0?1:0));}
 public override long GetTimestamp()=>ScenarioNs;
 public override long TimestampFrequency=>1_000_000_000;
 public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)=>throw new NotSupportedException("SNAPSHOT.CLOCK.FINANCIAL_OR_MONITOR_TIMER_NOT_QUALIFIED");
}
