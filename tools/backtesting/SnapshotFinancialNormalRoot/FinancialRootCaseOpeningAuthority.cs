using Ifm.SnapshotFinancialCaseSetup;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot;
internal sealed class FinancialRootCaseOpeningAuthority:IBacktestingOpeningCapitalAuthority
{
 readonly object sync=new();readonly SnapshotFinancialClock clock;readonly AttemptSupervisor owner;readonly FinancialCaseSetupSubject subject;readonly FinancialCaseSetupBlueprint blueprint;
 readonly Guid opening,source,qualification;OwnedEmulatorOpeningCapitalAuthority? bound;FinancialCaseOpeningGrant? cleanupOpening;
 internal FinancialCaseSetupSubject Subject=>subject;
 internal FinancialRootCaseOpeningAuthority(SnapshotFinancialClock clock,AttemptSupervisor owner,FinancialOwnedSubject actual,FinancialCaseSetupBlueprint blueprint,Guid opening,Guid source,Guid qualification)
 {
  blueprint.Validate();if(actual.RunId!=owner.Identity.RunId||actual.ControlGeneration!=owner.Identity.Generation||clock.RunId!=actual.RunId||clock.Generation!=actual.ClockGeneration||blueprint.Recipe.PortfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)!=actual.PortfolioId||blueprint.Recipe.FundId.ToString(System.Globalization.CultureInfo.InvariantCulture)!=actual.FundId||blueprint.Recipe.AccountAlias!=actual.AccountId||opening==Guid.Empty||source==Guid.Empty||qualification==Guid.Empty||new[]{opening,source,qualification}.Distinct().Count()!=3)throw new InvalidDataException("FINANCIAL.SETUP.EXACT_ORIGINAL_ROOT_REGISTRATION_REQUIRED");
  this.clock=clock;this.owner=owner;this.blueprint=blueprint;this.opening=opening;this.source=source;this.qualification=qualification;subject=new(actual.RunId,actual.ControlGeneration,actual.ClockGeneration,owner.Profile.Sha256);
 }
 internal FinancialCaseSetupInput Materialize(IReadOnlyList<TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StoredStrategyCatalogDefinition> actualPublished)
 {owner.RequireAdmission();subject.RequireCurrent(clock);return blueprint.Materialize(subject,actualPublished,[],opening,source,qualification);}
 internal FinancialCaseSetupInput MaterializePrepared(IReadOnlyList<TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StoredStrategyCatalogDefinition> actualPublished,FinancialCaseParameterInput[] parameters,ParameterAssignmentScope? scope,ParameterVersionRef? root)
 {owner.RequireAdmission();subject.RequireCurrent(clock);return blueprint.Materialize(subject,actualPublished,parameters,opening,source,qualification,scope,root);}
 internal OwnedEmulatorOpeningCapitalAuthority BindOnce(FinancialCaseSetupInput actual)
 {
  owner.RequireAdmission();subject.RequireCurrent(clock);if(actual.Subject!=subject)throw new InvalidDataException("FINANCIAL.SETUP.ORIGINAL_SUBJECT_CHANGED");FinancialCaseSetupOwner.Validate(actual);var grant=FinancialCaseSetupOwner.CreateGrant(actual);
  lock(sync){if(bound is not null){if(!bound.IsBoundTo(subject,grant))throw new InvalidOperationException("FINANCIAL.SETUP.OPENING_ALREADY_BOUND_TO_DIFFERENT_ACTUAL_INPUT");return bound;}cleanupOpening=grant;return bound=new(clock,subject,grant);}
 }
 internal FinancialCaseOpeningGrant ReadBoundCleanupOpening(){lock(sync)return cleanupOpening??throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_BOUND_OPENING_REQUIRED");}
 internal bool TryReadBoundCleanupOpening([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FinancialCaseOpeningGrant? actual)
 {lock(sync){actual=cleanupOpening;return actual is not null;}}
 public Guid OpeningOperationId{get{lock(sync)return bound?.OpeningOperationId??Guid.Empty;}}
 public bool Allows(IFinancialRequest request,FinancialBookConfiguration book,LedgerPostingRequest posting)
 {lock(sync){if(bound is null)return false;owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();return bound.Allows(request,book,posting);}}
 public bool AllowsQualification(ConfigureLedgerCommand request,FinancialBookConfiguration book,LedgerPostingCompletedEvent actualOpening)
 {lock(sync){if(bound is null)return false;owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();return bound.AllowsQualification(request,book,actualOpening);}}
}
