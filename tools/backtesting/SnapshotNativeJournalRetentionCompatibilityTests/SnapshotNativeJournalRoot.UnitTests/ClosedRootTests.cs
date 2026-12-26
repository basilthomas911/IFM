using Ifm.SnapshotNativeJournalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace Ifm.SnapshotNativeJournalRootTests;
public sealed class ClosedSourceRootTests
{
 [Fact]public void Real_root_host_factories_are_removed_before_any_can_start()
 {
  var invoked=0;var services=new ServiceCollection();services.AddSingleton<IHostedService>(_=>{invoked++;throw new InvalidOperationException("must not start");});
  using var injector=new Container();NativeJournalRootRestrictions.Close(services,injector);
  using var provider=services.BuildServiceProvider();Assert.Empty(provider.GetServices<IHostedService>());Assert.Equal(0,invoked);
 }
 [Fact]public void Microsoft_broker_factory_is_rejected_before_financial_construction()
 {
  var invoked=0;var services=new ServiceCollection();services.AddSingleton<ITradeBroker>(_=>{invoked++;throw new InvalidOperationException("financial factory");});
  using var injector=new Container();NativeJournalRootRestrictions.Close(services,injector);using var provider=services.BuildServiceProvider();
  Assert.Contains("FINANCIAL_OR_HOST_RESOLUTION_DENIED",Assert.Throws<InvalidOperationException>(()=>provider.GetRequiredService<ITradeBroker>()).Message);Assert.Equal(0,invoked);
 }
 [Fact]public void SimpleInjector_broker_factory_is_rejected_before_financial_construction()
 {
  var invoked=0;using var injector=new Container();injector.Options.EnableAutoVerification=false;
  injector.RegisterSingleton<ITradeBroker>(()=>{invoked++;throw new InvalidOperationException("financial factory");});NativeJournalRootRestrictions.Close(new ServiceCollection(),injector);
  Assert.Contains("FINANCIAL_OR_HOST_RESOLUTION_DENIED",Assert.Throws<ActivationException>(()=>injector.GetInstance<ITradeBroker>()).ToString());Assert.Equal(0,invoked);
 }
}

