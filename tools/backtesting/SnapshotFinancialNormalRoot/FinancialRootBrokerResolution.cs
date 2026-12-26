using SimpleInjector;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Resolves the normal broker from its original sealed SimpleInjector registration, never a second MS provider owner.</summary>
internal static class FinancialRootBrokerResolution
{
 internal static void RequireOwnedSingletonRegistration(Container original)
 {
  var registration=original.GetCurrentRegistrations().SingleOrDefault(x=>x.ServiceType==typeof(ITradeBroker));
  if(registration is null||registration.Lifestyle!=Lifestyle.Singleton)throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_BROKER_SINGLETON_REGISTRATION_REQUIRED");
 }
 internal static void RequireFactoryRegistrationClosure(Container original)
 {
  RequireOwnedSingletonRegistration(original);var registrations=original.GetCurrentRegistrations();
  foreach(var type in new[]{typeof(IFrameworkOrderExecutionBroker),typeof(IFrameworkBrokerAccount),typeof(IEmulatorLedgerStore),typeof(EmulatorLedger)})
  {var dependency=registrations.SingleOrDefault(x=>x.ServiceType==type);if(dependency is null||dependency.Lifestyle!=Lifestyle.Singleton)throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_BROKER_FACTORY_DEPENDENCY_REQUIRED:"+type.FullName);}
 }
 internal static ITradeBroker Resolve(Container original,string expectedAccount)
 {
  RequireOwnedSingletonRegistration(original);var broker=original.GetInstance<ITradeBroker>();
  if(broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=expectedAccount)throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_OWNED_EMULATOR_REQUIRED");
  return broker;
 }
}
