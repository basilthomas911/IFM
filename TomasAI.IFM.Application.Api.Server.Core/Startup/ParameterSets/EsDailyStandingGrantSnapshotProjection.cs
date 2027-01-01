using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Records normal preparation for the already-reserved original standing envelope; never changes global usage.</summary>
public static class EsDailyStandingGrantSnapshotProjection
{
 public static bool HasCompleteGenericPublication(EsDailyFinancialPublicationRequest request,EsDailySnapshotAuxiliaryPublication? publication,long available)
 {
  if(publication is null)return false;
  if(publication.Namespace!=request.Namespace||publication.EvaluationScopeId!=request.Scope||publication.Contract!=request.Contract||
   publication.SessionDate!=request.Session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)||publication.AvailableNs!=available||
   publication.Targets.Count!=4||!publication.Targets.Keys.ToHashSet().SetEquals(Enum.GetValues<EsDailyStrategyCode>()))
   throw new InvalidDataException("FINANCIAL.AUTHORITY.NORMAL_FINANCIAL_PUBLICATION_SCOPE_REQUIRED");
  return publication.Targets.Values.All(t=>t.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var v)&&v is EsDailyCanonicalValue.Map);
 }
 public static void RequirePlan(EsDailyExecutionPlan plan,EsDailyExecutionGrant grant)
 {
  if(plan.GrantId!=grant.GrantId||plan.OwnerGeneration!=grant.OwnerGeneration||plan.Account!=grant.AccountAlias||
   plan.Portfolio!=grant.PortfolioId||plan.Fund!=grant.FundId||plan.Book!=grant.BookId||
   plan.FinancialReference!=grant.AccountAlias||plan.Contract!=grant.ExactContract)
   throw new InvalidDataException("FINANCIAL.AUTHORITY.ORIGINAL_OWNED_PLAN_REQUIRED");
 }
 public const string ProducerVersion="NormalStandingGrantPreparation.v1";
 public static EsDailySnapshotAuxiliaryPublication Create(EsDailyFinancialPublicationRequest request,
  PortfolioDecisionFinancialState state,EsDailyExecutionGrant grant,
  IReadOnlyList<EsDailyPublishedPortfolioRiskPolicy> policies,long available)
 {
  var now=DateTime.UnixEpoch.AddTicks(available/100);
  if(!state.Book.MigrationQualified||state.Book.Funds.SingleOrDefault(f=>f.FundId==grant.FundId) is not{CanSpend:true}||state.Book.PortfolioId!=grant.PortfolioId||state.Book.BookId!=grant.BookId||state.Book.AuthorityEpoch!=grant.AuthorityEpoch||
   state.Book.ExecutionAccountReference!=grant.AccountAlias||state.FinancialRevision<grant.GrantRevision||
   state.CapturedAtUtc!=now||state.ValidUntilUtc<=now||grant.ValidUntilUtc<=now||request.Contract!=grant.ExactContract||
   policies.Count!=4||!policies.Select(p=>p.Strategy.ToString()).ToHashSet().SetEquals(Enum.GetNames<EsDailyStrategyCode>())||
   policies.Any(p=>p.PublishedSourceEventId<=0||!grant.DeploymentAuthorities.Contains(p.Authority)||
    p.SizingAuthority.PortfolioId!=grant.PortfolioId||p.SizingAuthority.FundId!=grant.FundId||
    p.SizingAuthority.DeploymentKey!=p.Authority.DeploymentKey||p.SizingAuthority.EvaluatedAtUtc!=now||
    p.SizingAuthority.ValidUntilUtc<=now||p.SizingAuthority.AvailableCash>grant.AvailableCash||
    !EsDailyCapturedRiskAuthorityCodec.HasAllRequiredScopes(p.SizingAuthority)))
   throw new InvalidDataException("FINANCIAL.AUTHORITY.EXACT_NORMAL_STANDING_GRANT_PREPARATION_REQUIRED");
  var hash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{state,grant,policies},EsDailySnapshotJson.CreateOptions())));
  EsDailyField<string> S(string s)=>EsDailyField<string>.Present(s);
  EsDailyField<EsDailyNumber> N(long n,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,ProducerVersion,ExactText:n.ToString(CultureInfo.InvariantCulture)));
  var receipt=new EsDailySourceReceipt{SourceId=S("NormalStandingGrantPreparation/"+grant.GrantId.ToString("D")),SourceVersion=S(ProducerVersion),
   StreamId=S(grant.PortfolioId.ToString(CultureInfo.InvariantCulture)),StreamRevision=N(state.FinancialRevision,"revision"),SourceEpoch=S(grant.AuthorityEpoch.ToString(CultureInfo.InvariantCulture)),
   ObservedNs=N(available,"nanoseconds"),AvailableNs=N(available,"nanoseconds"),PayloadSha256=S(hash),ClockDomain=S("UTC")};
  var targets=policies.ToImmutableDictionary(p=>Enum.Parse<EsDailyStrategyCode>(p.Strategy.ToString()),p=>new EsDailySnapshotAuxiliaryTarget{
   Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,
    EsDailyCapturedRiskAuthorityCodec.Write(new(request.Namespace,request.Scope,request.Contract,grant.AccountAlias,ProducerVersion,"Recorded",true,receipt,p.SizingAuthority)))});
  return new(request.Namespace,request.Scope,request.Contract,request.Session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),receipt.SourceId.Value!,available,0,targets);
 }
}
