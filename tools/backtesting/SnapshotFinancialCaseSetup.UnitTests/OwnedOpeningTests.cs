using Ifm.SnapshotFinancialCaseSetup;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Time;
public sealed class OwnedOpeningTests
{
 sealed class Clock:TimeProvider,IMessageFrameClockIdentity{public Guid? RunId{get;set;}=Guid.NewGuid();public Guid? Generation{get;set;}=Guid.NewGuid();public Guid? ReplayFrameId{get;set;}public string ClockDomainId=>"ControlledSetup.UTC";public IDisposable EnterReplayFrame(Guid run,Guid generation,Guid frame){if(RunId!=run||Generation!=generation)throw new InvalidOperationException();ReplayFrameId=frame;return new Leave(this);}sealed class Leave(Clock c):IDisposable{public void Dispose()=>c.ReplayFrameId=null;}public override DateTimeOffset GetUtcNow()=>new(2026,11,4,14,33,0,TimeSpan.Zero);}
 static (Clock Clock,FinancialCaseSetupSubject Subject,FinancialCaseOpeningGrant Grant) Input(){var c=new Clock();return(c,new(c.RunId!.Value,1,c.Generation!.Value,new('a',64)),new(101,201,701,"ControlledOwnedOnly","USD",100000,new(2026,11,4),Guid.NewGuid(),Guid.NewGuid(),new('b',64),Guid.NewGuid()));}
 static FinancialBookConfiguration Book(FinancialCaseOpeningGrant g)=>new(){PortfolioId=g.PortfolioId,BookId=g.BookId,Environment="Emulator",Currency="USD",ExecutionAccountReference=g.AccountAlias,Funds=[new(){FundId=g.FundId,CanSpend=false}]};
 static LedgerPostingRequest Posting(FinancialCaseSetupSubject s,FinancialCaseOpeningGrant g)=>new(){BookId=g.BookId,FundId=g.FundId,Currency="USD",Amount=g.Amount,TransactionKind=LedgerTransactionKind.OpeningBalance,AccountingDate=g.ValueDate,ValueDate=g.ValueDate,Source=new(){System=OwnedEmulatorOpeningCapitalAuthority.SourceSystem,SourceEntityId=$"{s.RunId:N}/{s.ControlGeneration}",SourceEventId=g.SourceEventId,SourceContentHash=g.FrozenInputSha256}};
 [Fact]public void Exact_owned_opening_requires_current_frame_and_original_origin_and_grants_no_development_exemption()
 {
  var(c,s,g)=Input();var authority=new OwnedEmulatorOpeningCapitalAuthority(c,s,g);var request=Substitute.For<IFinancialRequest>();request.OperationId.Returns(g.OperationId);request.PortfolioId.Returns(g.PortfolioId);var book=Book(g);var item=Posting(s,g);Assert.False(authority.Allows(request,book,item));c.ReplayFrameId=Guid.NewGuid();Assert.False(authority.Allows(request,book,item));MessageOrigins.ForPublication(request,c);Assert.True(authority.Allows(request,book,item));
  Assert.False(authority.Allows(request,book,item with{Amount=50000}));Assert.False(authority.Allows(request,book,item with{Source=item.Source with{SourceEntityId="foreign"}}));Assert.False(authority.Allows(request,book with{Environment="Live"},item));c.ReplayFrameId=Guid.NewGuid();Assert.False(authority.Allows(request,book,item));Assert.False(book.MigrationQualified);Assert.False(book.DevelopmentQualificationsExempt);Assert.False(book.Funds[0].CanSpend);
 }
 [Fact]public void Wrong_clock_scope_and_underfunded_grant_are_rejected_without_root_construction()
 {
  var(c,s,g)=Input();Assert.Throws<ArgumentException>(()=>new OwnedEmulatorOpeningCapitalAuthority(c,s with{RunId=Guid.NewGuid()},g));Assert.Throws<ArgumentException>(()=>new OwnedEmulatorOpeningCapitalAuthority(c,s,g with{Amount=50000}));Assert.Throws<ArgumentException>(()=>new OwnedEmulatorOpeningCapitalAuthority(c,s,g with{QualificationOperationId=Guid.Empty}));
 }
 [Fact]public void Registration_adds_only_one_exact_capability_and_keeps_backtesting_development_policy_false()
 {
  var(c,s,g)=Input();var services=new ServiceCollection();var development=new FinancialDevelopmentPolicy(false);services.AddSingleton(development);var authority=OwnedEmulatorSetupRegistration.Register(services,c,s,g);Assert.Single(services,d=>d.ServiceType==typeof(IBacktestingOpeningCapitalAuthority));Assert.Same(development,services.Single(d=>d.ServiceType==typeof(FinancialDevelopmentPolicy)).ImplementationInstance);Assert.False(development.TradingBook(Book(g)).DevelopmentQualificationsExempt);Assert.Throws<InvalidOperationException>(()=>OwnedEmulatorSetupRegistration.Register(services,c,s,g));Assert.True(authority.IsBoundTo(s,g));
 }
}
