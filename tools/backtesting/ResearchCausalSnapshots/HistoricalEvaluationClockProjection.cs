namespace Ifm.ResearchCausalSnapshots;
/// <summary>The original/model snapshot retains nanoseconds; evaluation occurs at the next representable C# UTC tick.</summary>
public static class HistoricalEvaluationClockProjection
{
 public static long CeilToUtcTick(long modeledCreationNs)
 {
  if(modeledCreationNs<=0)throw new ArgumentOutOfRangeException(nameof(modeledCreationNs));var remainder=modeledCreationNs%100;
  return remainder==0?modeledCreationNs:checked(modeledCreationNs+100-remainder);
 }
}
