using System.Text.Json.Nodes;
using static TomasAI.IFM.Application.Backtesting.CaseBindings.ReplayRuntimeBindingCompiler;

namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>Closed field sets transcribed from the existing worker's versioned records. Unknown future shapes fail closed.</summary>
static class WorkerTemplateShape
{
    static readonly Dictionary<string,string> Fields=new(StringComparer.Ordinal)
    {
        ["Dataset"]="Version NativeLibrary OriginalDefinitions Definitions OriginalWarmup Warmup MarketArchives Contract ProviderSymbol Instrument Publisher ValueDate InitialHistoryStartUtc BusinessStartUtc BusinessExclusiveEndUtc AdditionalWarmup EconomicCalendar InitializationPublicationStartUtc AdditionalEconomicCalendars ReplayExecutable CompanionFutures Historical ReferenceData",
        ["Preset"]="Version HistoricalManifest FinancialRecipe FinancialRecipeSha256 StopRiskPolicy FuturesCashPolicy IntradayFuturesMarginPerContractUsd CommissionPerContractSideUsd SlippageTicks BrokerResponseLatency MaximumQuoteAge PhysicalLifetime PhysicalStallBudget SourceReadBudget QuoteProjection QualificationCase PreparedHistoryFixture CaseData ParameterImport RegimeProfiles AssessmentProfiles CapabilityProfile WorkloadProfile Resources IndicatorSeedAsOfUtc IndicatorSeedAvailabilityContract",
        ["LocalFile"]="ContentId Bytes Sha256",
        ["Definitions"]="Dataset SourceSha256 PreparedContentId PreparedLength PreparedSha256",
        ["Warmup"]="Dataset SourceSha256 PreparedContentId PreparedLength PreparedSha256 Contract ProviderSymbol Instrument Publisher CoverageStartUtc CoverageExclusiveEndUtc OriginalBarSeconds MinimumPriceIncrementNanounits",
        ["MarketArchive"]="SourceId NativeSource ContentId Bytes Sha256 CoverageStartUtc CoverageExclusiveEndUtc",
        ["WarmupDependency"]="Original Prepared",
        ["Companion"]="OriginalDefinitions Definitions OriginalWarmup Warmup MarketArchives Contract ProviderSymbol Instrument Publisher AdditionalWarmup",
        ["Historical"]="PackageRoot Inputs Profiles",
        ["HistoricalInput"]="Source Scope AvailableEndUtc",
        ["HistoricalScope"]="Dataset Symbols Schema Symbology StartUtc EndUtc RecordLimit RequestHash",
        ["HistoricalProfile"]="MarketSeriesIdentity Dataset Symbols Symbology ContractId",
        ["ReferenceData"]="PackageRoot Calendar Treasury TreasuryConvention TreasuryPublications",
        ["ReferenceSource"]="Source FromInclusive ToInclusive",
        ["TreasuryConvention"]="Source SourceSeriesId Convention Version EvidenceId",
        ["TreasuryPublications"]="Version CoverageFromUtc CoverageUntilUtc Publications TimeZoneId",
        ["TreasuryPublication"]="ValueDate AvailableByUtc",
        ["FinancialRecipe"]="Version BaselineIdentity PortfolioId FundId PolicyId BookId AccountAlias Limits ChartIds PeriodStart PeriodEnd EffectiveFromUtc ExpiresAtUtc FuturesCashPolicy",
        ["FinancialLimits"]="ProtectedReserveUsd MaximumRiskPerTradeUsd MaximumAggregateRiskUsd MaximumMarginUsd MaximumGrossNotionalUsd MaximumDrawdownUsd MaximumContracts MaximumOpenPositions",
        ["ChartIds"]="Cash Equity Expense Asset UnrealizedPnl RealizedPnl",
        ["StopRiskPolicy"]="Version PerTradeRiskFraction RoundTripCommissionUsd ExecutionAllowanceTicks",
        ["CaseData"]="Version Id ReferenceManifestSha256 StartUtc ExclusiveEndUtc Funding Lifecycle Publications Sources Components Roots WorkflowAssignments",
        ["Funding"]="InitialCapitalUsd ExchangeMarginPerContractUsd BackingPerContractUsd MaximumContracts PerTradeRiskFraction MaximumRiskPerTradeUsd",
        ["Lifecycle"]="StrategyPolicy EntryEvidence PnlSign ExitReason SignedQuantity RequireQualifiedPressure",
        ["Publication"]="Component SetId Version PayloadSha256 AvailableAtUtc EffectiveFromUtc Scope AssignmentRevision",
        ["Source"]="Id Kind RelativePath Bytes Sha256 Schema ProducerVersion Contracts CoverageStartUtc CoverageExclusiveEndUtc AvailableAtUtc",
        ["Component"]="Id Dependencies SourceIds RequiredApiSignatures LogicalTimerOwners ExternalEffects",
        ["WorkflowAssignment"]="PortfolioId FundId FundName Family InstrumentRoot Horizon DeploymentId DeploymentVersion MandateVersion EffectiveFromUtc EffectiveUntilUtc",
        ["Resources"]="StartupCausalReceiptLimit"
    };
    public static void Validate(JsonObject dataset,JsonObject preset)
    {
        Check(dataset,"Dataset");Check(preset,"Preset");
        if(Number(dataset,"Version")!=2||Number(preset,"Version")!=2)Fail("BIND.WORKER_VERSION","Only the version 2 single-session normal worker boundary is supported.");
        foreach(var key in new[]{"NativeLibrary","OriginalDefinitions","OriginalWarmup","ReplayExecutable","EconomicCalendar"})Check(Object(dataset[key]),"LocalFile");
        Check(Object(dataset["Definitions"]),"Definitions");Check(Object(dataset["Warmup"]),"Warmup");
        Many(dataset,"MarketArchives","MarketArchive");Many(dataset,"AdditionalEconomicCalendars","LocalFile");WarmupDependencies(dataset);
        foreach(var row in Array(dataset,"CompanionFutures"))
        {
            var companion=Object(row);Check(companion,"Companion");foreach(var key in new[]{"OriginalDefinitions","OriginalWarmup"})Check(Object(companion[key]),"LocalFile");
            Check(Object(companion["Definitions"]),"Definitions");Check(Object(companion["Warmup"]),"Warmup");Many(companion,"MarketArchives","MarketArchive");WarmupDependencies(companion);
        }
        var historical=Object(dataset["Historical"]);Check(historical,"Historical");Many(historical,"Profiles","HistoricalProfile");
        foreach(var row in Array(historical,"Inputs")){var input=Object(row);Check(input,"HistoricalInput");Check(Object(input["Source"]),"Source");Check(Object(input["Scope"]),"HistoricalScope");}
        var reference=Object(dataset["ReferenceData"]);Check(reference,"ReferenceData");foreach(var key in new[]{"Calendar","Treasury"}){var source=Object(reference[key]);Check(source,"ReferenceSource");Check(Object(source["Source"]),"Source");}
        Check(Object(reference["TreasuryConvention"]),"TreasuryConvention");var treasury=Object(reference["TreasuryPublications"]);Check(treasury,"TreasuryPublications");Many(treasury,"Publications","TreasuryPublication");
        foreach(var key in new[]{"HistoricalManifest","PreparedHistoryFixture","ParameterImport","RegimeProfiles","AssessmentProfiles","CapabilityProfile"})Check(Object(preset[key]),"LocalFile");
        var recipe=Object(preset["FinancialRecipe"]);Check(recipe,"FinancialRecipe");Check(Object(recipe["Limits"]),"FinancialLimits");Check(Object(recipe["ChartIds"]),"ChartIds");Check(Object(preset["StopRiskPolicy"]),"StopRiskPolicy");Check(Object(preset["Resources"]),"Resources");
        var data=Object(preset["CaseData"]);Check(data,"CaseData");Check(Object(data["Funding"]),"Funding");Check(Object(data["Lifecycle"]),"Lifecycle");Many(data,"Publications","Publication");Many(data,"Sources","Source");Many(data,"Components","Component");Many(data,"WorkflowAssignments","WorkflowAssignment");
    }
    static void Check(JsonObject value,string kind)
    {
        Only(value,Fields[kind]);
        var optional=kind switch{"Dataset"=>"AdditionalWarmup EconomicCalendar InitializationPublicationStartUtc AdditionalEconomicCalendars ReplayExecutable CompanionFutures Historical ReferenceData","Preset"=>"QualificationCase QuoteProjection","Companion"=>"AdditionalWarmup","Warmup"=>"MinimumPriceIncrementNanounits","CaseData"=>"WorkflowAssignments",_=>""};
        var optionalFields=optional.Split(' ').ToHashSet(StringComparer.Ordinal);
        foreach(var key in Fields[kind].Split(' '))if(!value.ContainsKey(key)&&!optionalFields.Contains(key))Fail("BIND.MISSING_FIELD",kind+" requires explicit "+key+".");
    }
    static void Many(JsonObject value,string key,string kind){foreach(var row in Array(value,key))Check(Object(row),kind);}
    static JsonArray Array(JsonObject value,string key)=>value[key] as JsonArray??new();
    static void WarmupDependencies(JsonObject value)
    {foreach(var row in Array(value,"AdditionalWarmup")){var dependency=Object(row);Check(dependency,"WarmupDependency");Check(Object(dependency["Original"]),"LocalFile");Check(Object(dependency["Prepared"]),"Warmup");}}
}
