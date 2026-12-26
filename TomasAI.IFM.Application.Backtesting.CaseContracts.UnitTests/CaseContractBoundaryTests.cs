using System.Text;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

namespace TomasAI.IFM.Application.Backtesting.CaseContracts.UnitTests;

public sealed class CaseContractBoundaryTests
{
    static JsonObject Root()=>Read("ApplicationBacktestCase.v1");
    static JsonObject Read(string id)=>JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures",id+".json")))!.AsObject();
    [Fact] public void Every_machine_schema_has_a_valid_finite_shape_fixture()
    {
        Assert.Equal(20,CaseSchemaCatalog.SchemaIds.Count);
        foreach(var id in CaseSchemaCatalog.SchemaIds)Assert.NotNull(CaseContractValidator.Validate(Read(id),id));
    }
    [Fact] public void Result_and_catalog_are_detached_and_validation_has_no_application_dependencies()
    {
        var input=Root();var result=CaseContractValidator.Validate(input);result.Document["caseId"]="mutated";
        Assert.NotEqual("mutated",input["caseId"]!.GetValue<string>());
        var first=CaseSchemaCatalog.Read("ApplicationBacktestCase.v1");first.Clear();Assert.NotEmpty(CaseSchemaCatalog.Read("ApplicationBacktestCase.v1"));
        Assert.DoesNotContain(typeof(CaseContractValidator).Assembly.GetReferencedAssemblies(),row=>row.Name!.StartsWith("TomasAI.IFM.",StringComparison.Ordinal));
    }
    [Theory]
    [InlineData("unknown")][InlineData("missing")][InlineData("version")][InlineData("hash")][InlineData("uppercaseHash")][InlineData("bytesZero")][InlineData("bytesFraction")]
    [InlineData("workload")][InlineData("options")][InlineData("timeOrder")][InlineData("timezone")][InlineData("futureSeed")][InlineData("happyFault")][InlineData("wrongRoleSchema")][InlineData("unknownSchema")]
    public void Root_rejects_invalid_boundaries(string fault)
    {
        var root=Root();var reference=root["reference"]!.AsObject();
        switch(fault)
        {
            case "unknown":root["script"]="run";break;case "missing":root.Remove("executionProfile");break;
            case "version":root["schemaVersion"]=2;break;case "hash":reference["sha256"]="abc";break;
            case "uppercaseHash":reference["sha256"]=new string('A',64);break;case "bytesZero":reference["bytes"]=0;break;
            case "bytesFraction":reference["bytes"]=1.2;break;case "workload":root["featuresUnderTest"]!["workloadProfile"]="FullTrading.v1";break;
            case "options":root["featuresUnderTest"]!["optionsExcluded"]=false;break;
            case "timeOrder":root["time"]!["businessEndExclusiveUtc"]="2026-11-04T14:00:00Z";break;
            case "timezone":root["time"]!["timezone"]="Eastern Standard Time";break;
            case "futureSeed":root["time"]!["indicatorSeedAsOfUtc"]="2026-11-04T15:00:00Z";root["time"]!["indicatorSeedAvailabilityContract"]="ControlledBarIntervalEnd.v1";break;
            case "happyFault":root["orchestrationProfile"]=reference.DeepClone();break;
            case "wrongRoleSchema":reference["schemaId"]="ExecutionProfile.v1";break;
            case "unknownSchema":reference["schemaId"]="Executable.TradingApi.v1";break;
        }
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(root));
    }
    [Theory][InlineData("{\"schemaVersion\":1,\"schemaVersion\":1}")][InlineData("{\"outer\":{\"x\":1,\"x\":2}}")][InlineData("{\"x\":NaN}")][InlineData("{\"x\":1e999}")]
    public void Strict_json_rejects_duplicates_and_nonfinite_values(string json)
        =>Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(Encoding.UTF8.GetBytes(json)));
    [Fact] public void Rejects_invalid_utf8_and_oversized_documents()
    {
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(new byte[]{123,34,0xff,34,58,49,125}));
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(new byte[CaseContractValidator.MaximumDocumentBytes+1]));
    }
    [Theory][InlineData("operator")][InlineData("moneyFloat")][InlineData("operandType")][InlineData("unknownUnit")][InlineData("zeroTimeout")][InlineData("cleanupReserve")][InlineData("tooManyCharts")][InlineData("opaqueAsJson")]
    public void Typed_nested_contracts_reject_executable_or_unbounded_values(string fault)
    {
        var id=fault is "operator"?"Assertions.v1":fault is "moneyFloat"?"Money.v1":fault is "operandType" or "unknownUnit"?"TypedValue.v1":"ResourceProfile.v1";
        var value=Read(id);
        switch(fault)
        {
            case "operator":value["assertions"]![0]!["operator"]="ExecuteScript";break;
            case "moneyFloat":value["amount"]=25000.1;break;
            case "operandType":value["type"]="Integer";value["value"]="1";break;
            case "unknownUnit":value["unit"]="ApproximateDollars";break;
            case "zeroTimeout":value["limits"]!["ioTimeout"]!["value"]=0;break;
            case "cleanupReserve":value["cleanupReservePhysicalSeconds"]=1800;break;
            case "tooManyCharts":value["chart"]!["maximumCharts"]=17;break;
            case "opaqueAsJson":id="DBN.Mbp10.v3";break;
        }
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,id));
    }
    [Fact] public void Descriptor_requires_exact_one_location_and_version_and_registered_opaque_codec()
    {
        var descriptor=Read("Descriptor.v1");descriptor["path"]="input.bin";
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(descriptor,"Descriptor.v1"));
        descriptor.Remove("contentId");descriptor["schemaId"]="DBN.Mbp10.v3";descriptor["schemaVersion"]=3;
        Assert.NotNull(CaseContractValidator.Validate(descriptor,"Descriptor.v1"));
        descriptor["schemaVersion"]=1;Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(descriptor,"Descriptor.v1"));
    }
    [Theory][InlineData("metrics")][InlineData("calendar")][InlineData("orchestration")][InlineData("reusable")]
    public void Opaque_bytes_cannot_replace_a_required_profile_contract(string fault)
    {
        var root=Root();var opaque=Read("Descriptor.v1");
        if(fault=="metrics") {var resource=Read("ResourceProfile.v1");resource["metricsProfile"]=opaque;Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(resource,"ResourceProfile.v1"));return;}
        if(fault=="calendar")root["time"]!["calendar"]=opaque;
        if(fault=="orchestration"){root["casePurpose"]="Regression";root["orchestrationProfile"]=opaque;}
        if(fault=="reusable")root["reusablePreparation"]=new JsonArray(opaque);
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(root));
    }
    [Theory][InlineData("String","USD")][InlineData("Boolean","Contracts")][InlineData("Integer","Text")][InlineData("String","UtcTimestamp")]
    public void Typed_operands_enforce_unit_type_compatibility(string type,string unit)
    {
        var value=Read("TypedValue.v1");value["type"]=type;value["unit"]=unit;value["instrument"]="ES20261218";value["currency"]="USD";value["financialRole"]="RealizedPnl";
        value["value"]=type=="Boolean"?JsonValue.Create(true):type=="Integer"?JsonValue.Create(1):JsonValue.Create("not-money");
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,"TypedValue.v1"));
    }
    [Theory][InlineData("negativeMargin")][InlineData("capitalRole")][InlineData("riskMultiplier")][InlineData("riskFraction")][InlineData("negativeFee")][InlineData("quantityInstrument")][InlineData("duplicateMetrics")][InlineData("duplicateComponents")][InlineData("tolerance")]
    public void Financial_identity_and_metric_semantics_are_not_generic_json(string fault)
    {
        var id=fault is "negativeFee" or "quantityInstrument"?"ExecutionProfile.v1":fault=="duplicateMetrics"?"MetricsProfile.v1":fault=="duplicateComponents"?"ReferenceManifest.v1":fault=="tolerance"?"Assertions.v1":"StartingState.v1";
        var value=Read(id);
        switch(fault)
        {
            case "negativeMargin":value["configuredMarginPerContract"]!["amount"]="-1";value["allocatedFundingPerContract"]!["amount"]="-1";break;
            case "capitalRole":value["capital"]!["financialRole"]="RealizedPnl";break;
            case "riskMultiplier":value["riskFraction"]!["unit"]="Multiplier";break;
            case "riskFraction":value["riskFraction"]!["value"]="1.01";break;
            case "negativeFee":value["commissionPerContractSide"]!["amount"]="-1";break;
            case "quantityInstrument":value["quantity"]!["instrument"]="VX20261118";break;
            case "duplicateMetrics":value["metrics"]!.AsArray().Add(value["metrics"]![0]!.DeepClone());break;
            case "duplicateComponents":value["enabledComponents"]!.AsArray().Add(value["enabledComponents"]![0]!.DeepClone());break;
            case "tolerance":value["assertions"]![0]!["comparator"]="AbsoluteTolerance";value["assertions"]![0]!["tolerance"]=new JsonObject{["type"]="Integer",["value"]=-1,["unit"]="Count"};break;
        }
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,id));
    }

    [Theory][InlineData("PhaseTransition")][InlineData("SourceOrdinal")][InlineData("BusinessCut")][InlineData("AdapterBoundary")][InlineData("PhysicalElapsed")]
    public void Orchestration_triggers_require_exact_payload_without_foreign_fields(string kind)
    {
        var profile=Read("OrchestrationProfile.v1");var action=new JsonObject{["id"]="stop-once",["primitive"]="RequestStop",["targetRole"]="controller",["capability"]="stop-v1",["trigger"]=new JsonObject{["kind"]=kind,["edge"]="After"},["bounds"]=new JsonObject{["maximumOccurrences"]=1,["duration"]=new JsonObject{["value"]=1,["unit"]="Seconds"},["maximumBytes"]=1},["assertionIds"]=new JsonArray("safety")};
        profile["actions"]!.AsArray().Add(action);
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(profile,"OrchestrationProfile.v1"));
        var trigger=action["trigger"]!.AsObject();
        switch(kind){case "PhaseTransition":trigger["phase"]="Startup";break;case "SourceOrdinal":trigger["sourceRole"]="es";trigger["ordinal"]=1;break;case "BusinessCut":trigger["utc"]="2026-11-04T14:25:00Z";break;case "AdapterBoundary":trigger["boundary"]="writer";break;case "PhysicalElapsed":trigger["duration"]=new JsonObject{["value"]=1,["unit"]="Seconds"};break;}
        Assert.NotNull(CaseContractValidator.Validate(profile,"OrchestrationProfile.v1"));
        trigger["ordinal"]=2; if(kind=="SourceOrdinal")trigger["phase"]="Unexpected";
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(profile,"OrchestrationProfile.v1"));
    }
    [Theory][InlineData("commands")][InlineData("policy")][InlineData("metricCurrency")][InlineData("actualRole")]
    public void Normal_owner_and_evidence_roles_cannot_be_replaced_by_unrelated_payloads(string fault)
    {
        var id=fault=="commands"?"StartingState.v1":fault=="policy"?"ExecutionProfile.v1":fault=="metricCurrency"?"MetricsProfile.v1":"Assertions.v1";var value=Read(id);
        if(fault=="commands")value["normalOwnerCommands"]![0]!["schemaId"]="Binary.Exe.v1";
        if(fault=="policy")value["policyPublications"]![0]!["schemaId"]="Binary.Exe.v1";
        if(fault=="metricCurrency")value["metrics"]![0]!.AsObject().Remove("currency");
        if(fault=="actualRole")value["assertions"]![0]!["actual"]!["sourceRole"]="UndeclaredSource";
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,id));
    }

    [Theory][InlineData("caseCut")][InlineData("sourceAvailability")][InlineData("transformed")]
    public void Controlled_availability_and_transformations_cannot_claim_recorded_provenance(string fault)
    {
        var id=fault=="caseCut"?"ApplicationBacktestCase.v1":fault=="sourceAvailability"?"SourcesManifest.v1":"Provenance.v1";var value=Read(id);
        if(fault=="caseCut"){value["time"]!["indicatorSeedAsOfUtc"]="2026-11-04T14:25:00Z";value["time"]!["indicatorSeedAvailabilityContract"]="ControlledBarIntervalEnd.v1";}
        if(fault=="sourceAvailability")value["sources"]![0]!["availabilityModel"]="ControlledBarIntervalEnd.v1";
        if(fault=="transformed")value["transformations"]!.AsArray().Add(new JsonObject{["id"]="date-shift",["version"]="v1",["description"]="Explicit controlled transformation",["inputSha256"]=new string('0',64)});
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,id));
    }

    [Theory][InlineData("2026-11-04T14:25Z")][InlineData("2026-11-04T14:25:00.020000001Z")][InlineData("2026-11-04T14:25:00-00:00")]
    public void Case_clock_timestamps_require_exact_utc_seconds_without_precision_loss(string timestamp)
    {
        var root=Root();root["time"]!["admissionUtc"]=timestamp;
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(root));
    }

    [Theory][InlineData("EmaRegimeWarmupService/Daily")][InlineData("MarketDataClientReceiver/Reconcile")]
    public void Exact_normal_timer_owner_names_accept_slash_without_becoming_paths(string owner)
    {
        var registry=Read("CapabilityRegistry.v1");registry["components"]![0]!["timerOwners"]=new JsonArray(owner);
        var accepted=CaseContractValidator.Validate(registry,"CapabilityRegistry.v1");
        Assert.Equal(owner,accepted.Document["components"]![0]!["timerOwners"]![0]!.GetValue<string>());
        registry["components"]![0]!["timerOwners"]=new JsonArray(owner+"\n");
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(registry,"CapabilityRegistry.v1"));
    }

}
