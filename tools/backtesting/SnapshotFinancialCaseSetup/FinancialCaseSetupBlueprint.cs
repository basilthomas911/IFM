using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace Ifm.SnapshotFinancialCaseSetup;
/// <summary>Case-authored data, not a claimed publication, book, authority or Ready receipt.</summary>
public sealed record FinancialCaseSetupBlueprint(int Version,string Classification,FinancialCaseBaselineRecipe Recipe,
 DateOnly ValueDate,decimal InitialCapitalUsd,decimal MarginPerContractUsd,decimal VariationReservePerContractUsd,decimal FeePerSideUsd)
{
 public void Validate(){Recipe.Validate();if(Version!=1||Classification!="SyntheticControlled"||InitialCapitalUsd!=100000m||MarginPerContractUsd!=50000m||Recipe.Limits.MaximumMarginUsd!=MarginPerContractUsd||VariationReservePerContractUsd!=1000m||FeePerSideUsd!=1m||ValueDate<Recipe.PeriodStart||ValueDate>Recipe.PeriodEnd)throw new InvalidDataException("FINANCIAL.SETUP.BLUEPRINT_INVALID");}
 /// <summary>The normal query owner must supply genuine published definitions; the importer verifies their exact hashes again before material effects.</summary>
 public FinancialCaseSetupInput Materialize(FinancialCaseSetupSubject subject,IReadOnlyList<StoredStrategyCatalogDefinition> actualPublished,FinancialCaseParameterInput[] parameters,Guid opening,Guid source,Guid qualification,ParameterAssignmentScope? assignmentScope=null,ParameterVersionRef? assignedRoot=null)
 {
  Validate();subject.Validate();var baseline=Recipe.Author(InitialCapitalUsd,actualPublished,true);var pins=actualPublished.Select(c=>new FinancialCaseCatalogPin(c.Definition.Key,c.ContentHash)).ToArray();FinancialCaseSetupOwner.ValidateImportData(parameters,pins,assignmentScope,assignedRoot);var sourceHash=FinancialCanonicalHash.Compute(new{Blueprint=this,Subject=subject,Catalogs=actualPublished.Select(c=>new{c.Definition.Key,c.ContentHash}).ToArray(),Parameters=parameters.Select(p=>p.Version.Reference).ToArray(),AssignmentScope=assignmentScope,AssignedRoot=assignedRoot,OpeningOperationId=opening,OpeningSourceEventId=source,QualificationOperationId=qualification}).ToLowerInvariant();
  var input=new FinancialCaseSetupInput(1,sourceHash,FinancialCanonicalHash.Compute(baseline),baseline,ValueDate,InitialCapitalUsd,opening,source,qualification){Subject=subject,MarginPerContractUsd=MarginPerContractUsd,VariationReservePerContractUsd=VariationReservePerContractUsd,FeePerSideUsd=FeePerSideUsd,ParameterVersions=parameters,CatalogPins=pins,AssignmentScope=assignmentScope,AssignedRoot=assignedRoot};FinancialCaseSetupOwner.Validate(input);return input;
 }
}
