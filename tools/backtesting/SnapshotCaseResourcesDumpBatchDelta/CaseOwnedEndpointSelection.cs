using TomasAI.IFM.Application.Backtesting.CaseBindings;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
/// <summary>One immutable endpoint selection for this physical backend owner.</summary>
internal sealed record CaseOwnedEndpointSelection(int PostgresPort,int NatsPort)
{
 internal static CaseOwnedEndpointSelection From(RuntimeBindingRequest request)
 {
  DailyFileReplayEnvironmentProfile.Require(request);
  return new(request.PostgresPort,new Uri(request.NatsUrl,UriKind.Absolute).Port);
 }
 internal static CaseOwnedEndpointSelection Bind(CaseOwnedEndpointSelection? previous,CaseOwnedEndpointSelection actual)
 {
  if(previous is not null&&previous!=actual)throw new InvalidDataException("RESOURCE.ENDPOINT.OWNER_CHANGED");
  return actual;
 }
}
