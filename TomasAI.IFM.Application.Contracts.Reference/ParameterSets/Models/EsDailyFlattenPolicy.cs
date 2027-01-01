namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

/// <summary>Published session exit cutoffs. Existing 15:55 publications remain readable;
/// newly authored policies default to 15:45. Strategy entry rules are separate.</summary>
public static class EsDailyFlattenPolicy
{
 public const int CurrentRegularMinute=945;
 public const int HistoricalRegularMinute=955;
 public const int ShortenedMinute=765;
 public static bool Supported(int regular,int shortened)=>(regular is CurrentRegularMinute or HistoricalRegularMinute)&&shortened==ShortenedMinute;
 public static int RequireRegularMinute(IEnumerable<EsDailyStrategyParameterSet> strategies)
 {
  var policies=strategies.ToArray();
  if(policies.Length==0||policies.Any(p=>!Supported(p.FlattenMinute,p.ShortenedFlattenMinute))||policies.Select(p=>p.FlattenMinute).Distinct().Count()!=1)
   throw new InvalidOperationException("ES_DAILY.PUBLISHED_FLATTEN_POLICY_MISMATCH");
  return policies[0].FlattenMinute;
 }
 public static int Minute(bool shortened,int regular)
 {
  if(!Supported(regular,ShortenedMinute))throw new ArgumentOutOfRangeException(nameof(regular));
  return shortened?ShortenedMinute:regular;
 }
}
