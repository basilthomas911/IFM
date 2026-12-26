using System.Text.Json;
using Ifm.SnapshotFinancialCaseSetup;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class ImportDataTests
{
 static FinancialCaseCatalogPin[] Pins()=>Enum.GetValues<EsDailyStrategyKind>().Select(k=>new FinancialCaseCatalogPin(EsDailyPolicyIds.ExecutionDeployment(k),new('a',64))).ToArray();
 static FinancialCaseSetupBlueprint Blueprint()=>JsonSerializer.Deserialize<FinancialCaseSetupBlueprint>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"blueprint.json")))!;
 [Fact] public void Authored_blueprint_has_explicit_funding_and_no_preexisting_authority(){var b=Blueprint();b.Validate();Assert.Equal(100000,b.InitialCapitalUsd);Assert.Equal(50000,b.MarginPerContractUsd);Assert.Equal(51001,b.MarginPerContractUsd+b.VariationReservePerContractUsd+b.FeePerSideUsd);Assert.Throws<InvalidDataException>(()=>(b with{InitialCapitalUsd=50000}).Validate());Assert.Throws<InvalidDataException>(()=>(b with{Classification="ObservedHistorical"}).Validate());}
 [Fact] public void Exact_four_catalog_input_allows_book_only_phase_without_claiming_published_receipts()=>FinancialCaseSetupOwner.ValidateImportData([],Pins(),null,null);
 [Fact] public void Duplicate_or_changed_catalog_or_missing_content_pin_is_rejected_before_ports(){var pins=Pins();Assert.Throws<InvalidDataException>(()=>FinancialCaseSetupOwner.ValidateImportData([],pins[..3],null,null));pins[3]=pins[0];Assert.Throws<InvalidDataException>(()=>FinancialCaseSetupOwner.ValidateImportData([],pins,null,null));pins=Pins();pins[0]=pins[0] with{ContentHash="not-an-original-content-hash"};Assert.Throws<InvalidDataException>(()=>FinancialCaseSetupOwner.ValidateImportData([],pins,null,null));}
 [Fact] public void Assignment_scope_is_not_silently_accepted_without_an_imported_root()=>Assert.Throws<InvalidDataException>(()=>FinancialCaseSetupOwner.ValidateImportData([],Pins(),new ParameterAssignmentScope("Unqualified","case","root","unknown","{}",new('a',64)),null));
 [Fact] public void Materialization_requires_actual_four_published_catalogs_instead_of_authored_ready(){var b=Blueprint();var subject=new FinancialCaseSetupSubject(Guid.NewGuid(),1,Guid.NewGuid(),new('a',64));Assert.Throws<InvalidDataException>(()=>b.Materialize(subject,[],[],Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()));}
}
