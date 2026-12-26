using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialCaseSetup;
public static class OwnedEmulatorSetupRegistration
{
 /// <summary>One exact owned opening capability; never replaces FinancialDevelopmentPolicy or claims an initialized book.</summary>
 public static OwnedEmulatorOpeningCapitalAuthority Register(IServiceCollection services,TimeProvider clock,FinancialCaseSetupSubject subject,FinancialCaseOpeningGrant grant)
 {
  ArgumentNullException.ThrowIfNull(services);
  if(services.Any(d=>d.ServiceType==typeof(IBacktestingOpeningCapitalAuthority)||d.ServiceType==typeof(OwnedEmulatorOpeningCapitalAuthority)))throw new InvalidOperationException("FINANCIAL.SETUP.OPENING_AUTHORITY_ALREADY_BOUND");
  var authority=new OwnedEmulatorOpeningCapitalAuthority(clock,subject,grant);services.AddSingleton(authority);services.AddSingleton<IBacktestingOpeningCapitalAuthority>(authority);return authority;
 }
}
