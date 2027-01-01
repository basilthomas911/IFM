using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests;
public sealed class NormalCompositionTests
{
 [Fact] public async Task Normal_registration_uses_existing_readonly_transaction_owner_and_explicit_capture_scope()
 {
  var f=new PresentationFixture();var source=new PresentationFixture.NeverWrite();var services=new ServiceCollection();
  services.AddSingleton<IPostgresEventTransaction>(source);
  var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"AppSettings:EsDailySnapshot:Namespace",f.Scope.Namespace},{"AppSettings:EsDailySnapshot:EvaluationScopeId",f.Scope.EvaluationScopeId}}).Build();
  services.AddEsDailySnapshotPresentation(config,"Controlled");using var provider=services.BuildServiceProvider();
  var reader=provider.GetRequiredService<IEsDailyPresentationReader>();Assert.IsType<EsDailyPresentationReader>(reader);
  var discovery=await reader.ReadAsync(new(){Kind=EsDailyPresentationKind.Capabilities});Assert.Equal(0,source.ReadOnlyCalls);Assert.NotEmpty(discovery.BodyUtf8);
  await Assert.ThrowsAsync<NotSupportedException>(()=>reader.ReadAsync(f.Query()));Assert.Equal(1,source.ReadOnlyCalls);
 }
 [Fact] public void Normal_registration_preserves_an_explicit_owner_supplied_scope()
 {
  var services=new ServiceCollection();var scope=new EsDailyPresentationScope("owned","scope",500);services.AddSingleton(scope);
  services.AddEsDailySnapshotPresentation(new ConfigurationBuilder().Build(),"Development");using var provider=services.BuildServiceProvider();Assert.Same(scope,provider.GetRequiredService<EsDailyPresentationScope>());
 }
 [Fact] public async Task Actual_reader_applies_its_finite_physical_deadline_to_owned_readonly_work()
 {
  var f=new PresentationFixture();var owner=new StallingOwner();var reader=new EsDailyPresentationReader(owner,f.Scope with{TimeoutMilliseconds=30});
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.ReadAsync(f.Query()));Assert.Equal(1,owner.ReadOnlyCalls);
 }
 sealed class StallingOwner:IPostgresEventTransaction
 {
  public int ReadOnlyCalls;
  public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> action,CancellationToken token=default)=>throw new InvalidOperationException("Writes prohibited");
  public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> action,CancellationToken token=default)=>throw new InvalidOperationException("Writes prohibited");
  public async Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> action,CancellationToken token=default){ReadOnlyCalls++;await Task.Delay(Timeout.InfiniteTimeSpan,token);throw new InvalidOperationException("Deadline was not applied");}
 }
}
