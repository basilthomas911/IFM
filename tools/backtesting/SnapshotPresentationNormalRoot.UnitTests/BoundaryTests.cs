using Ifm.SnapshotPresentationNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Query;
namespace SnapshotPresentationNormalRoot.UnitTests;
public class BoundaryTests
{
 [Fact]public void ActualRegistryContainsOnlyActualNormalReadonlyQueryActor(){var r=new PresentationQueryActorRegistry();Assert.Equal([typeof(IActor<EsDailySnapshotQueryActor>)],r.ActorTypes);r.RequireExact(r);Assert.Throws<InvalidOperationException>(()=>r.RequireExact(new PresentationQueryActorRegistry()));}
 [Fact]public void NoAutomaticHostedServiceCanSurviveClosedRole(){var s=new ServiceCollection();var calls=0;s.AddSingleton<IHostedService>(_=>{calls++;throw new Exception("must not construct");});using var c=new Container();PresentationQueryRestrictions.Close(s,c);using var p=s.BuildServiceProvider();Assert.Empty(p.GetServices<IHostedService>());Assert.Equal(0,calls);}
 [Fact]public void BrokerAndEvaluatorResolutionAreDeniedBeforeFactory(){var s=new ServiceCollection();var calls=0;s.AddSingleton<ITradeBroker>(_=>{calls++;throw new Exception("must not construct");});s.AddSingleton<IEsDailySnapshotCommandConsumer>(_=>{calls++;throw new Exception("must not construct");});using var c=new Container();PresentationQueryRestrictions.Close(s,c);using var p=s.BuildServiceProvider();Assert.Throws<InvalidOperationException>(()=>p.GetRequiredService<ITradeBroker>());Assert.Throws<InvalidOperationException>(()=>p.GetRequiredService<IEsDailySnapshotCommandConsumer>());Assert.Equal(0,calls);}
 [Fact]public void SimpleInjectorCannotConstructDeniedOwner(){using var c=new Container();var calls=0;c.Register<ITradeBroker>(()=>{calls++;throw new Exception("must not construct");});PresentationQueryRestrictions.Close(new ServiceCollection(),c);Assert.Throws<ActivationException>(()=>c.GetInstance<ITradeBroker>());Assert.Equal(0,calls);}
 [Fact]public void PublicFacadeHasOnlyNamedReadonlyOperations(){var m=typeof(PresentationQueryRoot).GetMethods(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.DeclaredOnly);Assert.Equal(new[]{"DescribeActualStartedQueryTransport","DisposeAsync","QueryThroughNormalActorAsync","StartAsync"}.Order(),m.Select(x=>x.Name).Order());Assert.DoesNotContain(m,x=>x.ReturnType==typeof(IServiceProvider)||x.ReturnType==typeof(IActorService));Assert.Equal(typeof(PresentationActualQueryTransportBinding),m.Single(x=>x.Name=="DescribeActualStartedQueryTransport").ReturnType);}
}
