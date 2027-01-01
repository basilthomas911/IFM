using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Read-only, explicitly loaded references to independently qualified historical receipts.</summary>
public sealed record BacktestingResidentFinancialEvidenceReference(string ReferenceId,JsonElement Evidence);
public sealed class BacktestingResidentFinancialEvidenceCatalog
{
 readonly ImmutableArray<BacktestingResidentFinancialEvidenceReference> references;
 public BacktestingResidentFinancialEvidenceCatalog():this([]){}
 public BacktestingResidentFinancialEvidenceCatalog(ImmutableArray<BacktestingResidentFinancialEvidenceReference> references)
 {
  if(references.IsDefault||references.Length>32||references.Any(r=>string.IsNullOrWhiteSpace(r.ReferenceId)||r.ReferenceId.Length>128||r.Evidence.ValueKind!=JsonValueKind.Object)||references.Select(r=>r.ReferenceId).Distinct(StringComparer.Ordinal).Count()!=references.Length)throw new ArgumentException("Explicit bounded historical evidence references required.");
  this.references=references.Select(r=>r with{Evidence=r.Evidence.Clone()}).ToImmutableArray();
 }
 public object Read(string? referenceId=null)
 {
  var items=referenceId is null?references:references.Where(r=>r.ReferenceId==referenceId).ToImmutableArray();
  if(referenceId is not null&&items.IsEmpty)throw new BacktestingControlFailure(404,"BACKTEST.FINANCIAL_REFERENCE.NOT_FOUND");
  return BacktestingResidentDisplayProjection.Bound(new{Schema="Backtesting.QualifiedFinancialReferences.v1",EvidenceScope="QualifiedHistoricalSP13Reference",CurrentRunFinancialEffects="NotEstablishedByHistoricalReferences",FinancialExecutionEnabled=false,References=items},"BACKTEST.FINANCIAL_REFERENCE.RESPONSE_LIMIT");
 }
}
