using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
public sealed class Sp04FinancialPublicationTests
{
 const long At=1793802780000000000;
 static readonly CatalogKey Deployment=new(StrategyCatalogKind.Deployment,Guid.Parse("a2dcaa72-e6c1-4ce3-8109-e3590021069c"),1);
 static readonly EsDailyFinancialPublicationRequest Request=new("IFM.Isolated","Test.Scope","ES20261218",new(2026,11,4));
 static DateTime Time(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
 static EsDailyField<T> P<T>(T v)where T:class=>EsDailyField<T>.Present(v);
 static ImmutableArray<CapacityLimit> Limits()
 {
  var values=ImmutableArray.CreateBuilder<CapacityLimit>();
  void Scope(CapacityScopeKind kind,string key,bool contracts){foreach(var m in new[]{(CapacityMeasure.SettlementCash,CapacityUnit.Usd),(CapacityMeasure.LossCharge,CapacityUnit.Usd),(CapacityMeasure.Margin,CapacityUnit.Usd),(CapacityMeasure.GrossNotional,CapacityUnit.Usd),(CapacityMeasure.PositionSlots,CapacityUnit.Positions)})values.Add(new(kind,key,m.Item1,m.Item2,1_000_000m,true));if(contracts)values.Add(new(kind,key,CapacityMeasure.GrossContracts,CapacityUnit.Contracts,kind==CapacityScopeKind.Fund?1:100,true));}
  Scope(CapacityScopeKind.Portfolio,FinancialScopeKeys.Portfolio(10),false);Scope(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(20),true);Scope(CapacityScopeKind.Deployment,FinancialScopeKeys.Deployment(Deployment),true);
  var u=FinancialScopeKeys.Underlying("ES","CME","USD");values.Add(new(CapacityScopeKind.Underlying,u,CapacityMeasure.Delta,CapacityUnit.NormalizedDelta,1000000));values.Add(new(CapacityScopeKind.Underlying,u,CapacityMeasure.Gamma,CapacityUnit.NormalizedGamma,1000000));values.Add(new(CapacityScopeKind.Underlying,u,CapacityMeasure.Vega,CapacityUnit.NormalizedVega,1000000));return values.ToImmutable();
 }
 static PortfolioDecisionFinancialState State()
 {
  var reference=new FinancialAuthorityReference{DeploymentKey=Deployment,ValidUntilUtc=Time(At+3_000_000_000)};
  var fund=new FinancialFundAuthority{FundId=20,CanSpend=true,Reference=reference,Limits=Limits().ToArray(),Deployments=[new(reference,[],3000m)]};
  return new(new(){PortfolioId=10,BookId=1,Currency="USD",Environment="Emulator",ExecutionAccountReference="Actual.Owner.Account",MigrationQualified=true,AuthorityEpoch=9,Funds=[fund]},17,[new(20,100000m,[new(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(20),CapacityMeasure.GrossContracts,CapacityUnit.Contracts,0,0,0)])],Time(At),Time(At+3_000_000_000),7);
 }
 static ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget> Targets()
 {
  var product=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"symbol",new EsDailyCanonicalValue.String("ES")},{"exchange",new EsDailyCanonicalValue.String("CME")},{"currency",new EsDailyCanonicalValue.String("USD")}}.ToImmutableArray());
  return Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(t=>t,_=>new EsDailySnapshotAuxiliaryTarget{Catalog=P(new EsDailyCatalogAssignment{DeploymentId=P(TradeSelectionContracts.KeyText(Deployment))}),Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add("ES.Daily.ResolvedProduct.v1",product)});
 }
 [Fact]public void ExactOwnerGenerationProducesIndependentAuthorityForEachTarget()
 {
  var state=State();var result=EsDailySnapshotFinancialProjection.Create(Request,state,20,Targets(),At+100);
  foreach(var t in result.Targets.Values){var captured=EsDailyCapturedRiskAuthorityCodec.Read(t.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);Assert.Equal("Recorded",captured.ProvenanceKind);Assert.Equal(10,captured.Authority.PortfolioId);Assert.Equal(20,captured.Authority.FundId);Assert.Equal(Deployment,captured.Authority.DeploymentKey);Assert.Equal(3000m,captured.Authority.PerTradeLossBudget);Assert.Equal(At+100,EsDailyCapturedRiskAuthorityCodec.AvailableNs(captured));Assert.Equal("17",captured.Receipt.StreamRevision.Value!.ExactText);Assert.True(EsDailyCapturedRiskAuthorityCodec.HasAllRequiredScopes(captured.Authority));}
  // Mutation of the old owner's array cannot change the already-captured canonical publication.
  state.Book.Funds[0].Limits[0]=state.Book.Funds[0].Limits[0] with{Maximum=0};var prior=EsDailyCapturedRiskAuthorityCodec.Read(result.Targets.Values.First().Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);Assert.NotEqual(0,prior.Authority.Limits[0].Maximum);
 }
 [Fact]public void MissingExpiredOrPartialOwnerNeverManufacturesFinancialReadiness()
 {
  var state=State();foreach(var changed in new[]{state with{ValidUntilUtc=Time(At)},state with{Book=state.Book with{MigrationQualified=false}},state with{Book=state.Book with{Funds=[state.Book.Funds[0] with{Limits=[]}]}}}){var result=EsDailySnapshotFinancialProjection.Create(Request,changed,20,Targets(),At+100);Assert.All(result.Targets.Values,t=>Assert.IsType<EsDailyCanonicalValue.Null>(t.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]));}
 }
 [Fact]public void MemoryUsesOwnAvailabilityCutAndBoundedRetention()
 {
  var memory=new EsDailySnapshotFinancialMemory();memory.Schedule(Request);for(var i=0;i<10;i++)memory.Publish(Request,EsDailySnapshotFinancialProjection.Missing(Request,At+i));Assert.Null(memory.Read(Request,At+1));Assert.NotNull(memory.Read(Request,At+2));Assert.Equal(At+9,memory.Read(Request,At+10)!.AvailableNs);
  for(var i=0;i<100;i++)memory.Schedule(Request with{Contract="ES"+i});Assert.Equal(64,memory.Requests().Length);
 }
}
