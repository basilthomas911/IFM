using Ifm.SnapshotFinancialNormalRoot;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
public sealed class FinancialRootRestrictionTests
{
 sealed class PoisonHosted:IHostedService
 {public static int Calls;public PoisonHosted(){Calls++;throw new Exception("Full host must never instantiate");}public Task StartAsync(CancellationToken t)=>throw new Exception();public Task StopAsync(CancellationToken t)=>throw new Exception();}
 [Fact]public async Task Microsoft_cache_factory_and_full_host_are_removed_before_resolution()
 {
  var calls=0;PoisonHosted.Calls=0;var services=new ServiceCollection();services.AddSingleton<IDistributedCache>(_=>{calls++;throw new Exception("Live cache factory must not execute");});services.AddSingleton<IHostedService,PoisonHosted>();
  await using var injector=new Container();FinancialRootRestrictions.Close(services,injector);await using var provider=services.BuildServiceProvider();
  Assert.Throws<InvalidOperationException>(()=>provider.GetRequiredService<IDistributedCache>());Assert.Empty(provider.GetServices<IHostedService>());Assert.Equal(0,calls);Assert.Equal(0,PoisonHosted.Calls);
 }
 [Fact]public async Task Injector_cache_factory_is_replaced_before_its_singleton_expression_can_construct_it()
 {
  var calls=0;var services=new ServiceCollection();await using var injector=new Container();injector.RegisterSingleton<IDistributedCache>(()=>{calls++;throw new Exception("Live cache factory must not execute");});
  FinancialRootRestrictions.Close(services,injector);Assert.Throws<ActivationException>(()=>injector.GetInstance<IDistributedCache>());Assert.Equal(0,calls);
 }
}
