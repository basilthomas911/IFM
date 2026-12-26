using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;

namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>Closed translation to the existing ReplayEsDataset/ReplayApplicationPreset wire boundary. No runtime admission.</summary>
public sealed class ReplayRuntimeBindingCompiler
{
    public CompiledReplayEnvelope Compile(AcceptedCasePackage package,ResolvedCasePackage resolved,PortableCoverageReceipt coverage,RuntimeBindingRequest bindings)
    {
        if(!coverage.CoverageValidated||coverage.PackageSha256!=package.RootSha256||coverage.ResolvedSha256!=resolved.Sha256)
            Fail("BIND.COVERAGE","A positive exact-package semantic coverage receipt is required.");
        return CompileCore(package,resolved,bindings,true,coverage.ReadDocument());
    }
    /// <summary>Useful for offline diagnostics; this never grants semantic coverage or execution permission.</summary>
    public CompiledReplayEnvelope Plan(AcceptedCasePackage package,ResolvedCasePackage resolved,RuntimeBindingRequest bindings)
        =>CompileCore(package,resolved,bindings,false,null);

    static CompiledReplayEnvelope CompileCore(AcceptedCasePackage package,ResolvedCasePackage resolved,RuntimeBindingRequest request,bool qualified,JsonObject? coverage)
    {
        // The resolver snapshot must belong to these exact accepted authored bytes.
        if(new CasePackageResolver().Resolve(package).Sha256!=resolved.Sha256)Fail("BIND.RESOLVED_IDENTITY","Resolved inputs do not match the accepted package.");
        var targets=DailyFileReplayEnvironmentProfile.Require(request);var root=package.ReadCase();var effective=resolved.ReadDocument();
        if(request.AccountRole!=effective["startingState"]!["accountRole"]!.GetValue<string>())Fail("BIND.ACCOUNT_ROLE","The caller must bind the authored logical financial account role.");
        if(effective["configuration"]!["workloadProfile"]!.GetValue<string>()!="DailyFutures.v1"||!effective["configuration"]!["optionsExcluded"]!.GetValue<bool>())Fail("BIND.WORKLOAD_UNSUPPORTED","Only the qualified Daily futures normal worker boundary is implemented.");
        if(effective["time"]!["firstExchangeDate"]!.GetValue<string>()!=effective["time"]!["lastExchangeDate"]!.GetValue<string>())Fail("BIND.SESSION_UNSUPPORTED","The selected raw-file owner supports a single qualified session.");
        if(root["workerAdapter"] is not JsonObject descriptor)Fail("BIND.ADAPTER_REQUIRED","A pinned worker adapter is required; no case-name or environment fallback exists.");
        var wrapper=package.Resolve((JsonObject)root["workerAdapter"]!).ReadDocument();
        if(wrapper["adapterPayload"] is not JsonObject payloadDescriptor)Fail("BIND.ADAPTER_REQUIRED","An exact adapter payload is required.");
        var payload=Parse(package.Resolve((JsonObject)wrapper["adapterPayload"]!).ReadBytes());
        Only(payload,"Version Dataset Preset SourceMappings");if(Number(payload,"Version")!=1)Fail("BIND.ADAPTER_VERSION","Unsupported normal worker adapter version.");
        var dataset=Object(payload["Dataset"]);var preset=Object(payload["Preset"]);
        WorkerTemplateShape.Validate(dataset,preset);
        var reference=package.Resolve(Object(root["reference"])).ReadDocument();
        void ReferenceFile(string role,JsonObject file,string codec)
        {
            var selected=((JsonArray)reference["artifacts"]!).Select(Object).SingleOrDefault(row=>Text(row,"role")==role);
            if(selected is null||Text(selected,"schemaId")!=codec||Text(selected,"sha256")!=Text(file,"Sha256"))Fail("BIND.REFERENCE_BINARY","The native worker boundary must use its exact declared reference binary role.");
        }
        ReferenceFile("reference-ifm_market_data_native",Object(dataset["NativeLibrary"]),"Binary.Dll.v1");
        ReferenceFile("reference-ifm-backtesting-market-data-sessions",Object(dataset["ReplayExecutable"]),"Binary.Exe.v1");
        void RequireCodec(JsonObject file,params string[] codecs)
        {var artifact=package.Artifacts.SingleOrDefault(row=>row.Sha256==Text(file,"Sha256"));if(artifact is null||!codecs.Contains(artifact.SchemaId,StringComparer.Ordinal))Fail("BIND.OWNER_CODEC","A dedicated normal owner must receive its exact supported input codec.");}
        RequireCodec(Object(preset["HistoricalManifest"]),"Json.EsDailyArchiveManifest.v1");RequireCodec(Object(preset["PreparedHistoryFixture"]),"Legacy.EsDailyPreparedHistory.v1");
        RequireCodec(Object(preset["ParameterImport"]),"MessagePack.ParameterImport.v1");RequireCodec(Object(preset["RegimeProfiles"]),"MessagePack.RegimeProfiles.v1");RequireCodec(Object(preset["AssessmentProfiles"]),"MessagePack.AssessmentProfiles.v1");
        RequireCodec(Object(preset["CapabilityProfile"]),"Json.NormalCapabilityProfile.v1","Json.W01CapabilityProfile.v1");
        if(Text(Object(preset["CapabilityProfile"]),"Sha256")!=Text(Object(preset["CaseData"]),"ReferenceManifestSha256"))Fail("BIND.NORMAL_PROFILE_PIN","The older normal worker case must retain the independently qualified normal capability profile identity.");
        CheckFinancial(package,effective,preset,dataset);
        CheckSources(package,effective,preset,dataset,payload);
        var artifacts=package.Artifacts.ToDictionary(row=>row.Sha256,StringComparer.Ordinal);
        var referenced=new HashSet<string>(StringComparer.Ordinal);
        JsonNode? Project(JsonNode? value)
        {
            if(value is JsonArray array)return new JsonArray(array.Select(Project).ToArray());
            if(value is not JsonObject obj)return value?.DeepClone();
            var output=new JsonObject();foreach(var pair in obj)
            {
                if(pair.Key is "Path" or "PreparedPath")Fail("BIND.PORTABLE_PATH","Adapter inputs cannot contain runtime or legacy file paths.");
                if(pair.Key=="ContentId")
                {
                    var hash=Content(pair.Value!.GetValue<string>());RequireArtifact(hash,Number(obj,"Bytes"),Text(obj,"Sha256"));output["Path"]=ReplayArtifactRuntimePath.Owned(targets.InputDirectory,hash,artifacts[hash].SchemaId);continue;
                }
                if(pair.Key=="PreparedContentId")
                {
                    var hash=Content(pair.Value!.GetValue<string>());RequireArtifact(hash,Number(obj,"PreparedLength"),Text(obj,"PreparedSha256"));output["PreparedPath"]=ReplayArtifactRuntimePath.Owned(targets.InputDirectory,hash,artifacts[hash].SchemaId);continue;
                }
                if(pair.Key=="PackageRoot")
                {if(pair.Value?.GetValue<string>()!="@RUN_INPUTS")Fail("BIND.PORTABLE_PATH","PackageRoot must be the explicit run-input token.");output[pair.Key]=targets.InputDirectory;continue;}
                if(pair.Key=="RelativePath")
                {
                    var hash=Text(obj,"Sha256");RequireArtifact(hash,Number(obj,"Bytes"),hash);output[pair.Key]=ReplayArtifactRuntimePath.Relative(hash,artifacts[hash].SchemaId);continue;
                }
                output[pair.Key]=Project(pair.Value);
            }
            return output;
        }
        void RequireArtifact(string hash,long bytes,string expected)
        {
            if(hash!=expected||!artifacts.TryGetValue(hash,out var artifact)||artifact.Bytes!=bytes)Fail("BIND.ARTIFACT_PIN","A normal worker file reference is not in the accepted portable graph.");
            referenced.Add(hash);
        }
        var source=Object(Project(dataset));var settings=Object(Project(preset));
        JsonObject? history=null;
        if(wrapper["historyBindings"] is JsonObject historyDescriptor)
        {
            history=Parse(package.Resolve(historyDescriptor).ReadBytes());PreparedHistoryBundle.ValidateManifest(package,history);
            var manifest=Object(history["originalManifest"]);
            if(Text(manifest,"sha256")!=Text(Object(preset["HistoricalManifest"]),"Sha256"))Fail("BIND.HISTORY_MANIFEST","History bundle does not belong to the exact normal historical manifest.");
            var resources=Object(effective["resourceProfile"]);var limits=Object(resources["limits"]);
            if(Number(history,"totalExpandedBytes")>Number(limits,"originalRetentionBytes")||checked(Number(history,"totalExpandedBytes")+package.Artifacts.Where(row=>row.SchemaId!="Zip.PreparedHistoryInputs.v1").Sum(row=>row.Bytes))>Number(limits,"diskBytes"))
                Fail("BIND.HISTORY_RESOURCE_BUDGET","Authentic historical originals exceed the explicit retention or disk budget.");
        }
        else if(settings["PreparedHistoryFixture"] is not null)Fail("BIND.HISTORY_BINDINGS_REQUIRED","Prepared history requires an authenticated original-input bundle and an explicit hash-to-owned-path adapter.");
        var receipt=new JsonObject{["Version"]=1,["PackageSha256"]=package.RootSha256,["ResolvedCaseSha256"]=resolved.Sha256,
            ["RunId"]=request.RunId.ToString(),["Generation"]=request.Generation,["RequestSha256"]=request.RequestSha256,
            ["InfrastructureInstance"]=request.InfrastructureInstance,["NamespaceKey"]=targets.NamespaceKey,
            ["TradingAuthorized"]=false,["RuntimeOwnershipVerified"]=false,["ServicesStarted"]=false,["CoverageValidated"]=qualified,
            ["RuntimeHostIntegrationRequired"]=true,["LaunchAuthorized"]=false,
            ["RequiresNormalWorkerAdmission"]=true,["RequiresPreparedHistoryPathAdapter"]=history is not null,
            ["ReferencedArtifacts"]=new JsonArray(referenced.Order(StringComparer.Ordinal).Select(hash=>(JsonNode)JsonValue.Create(hash)!).ToArray()),
            ["Postgres"]=new JsonObject{["Host"]=request.PostgresHost,["Port"]=request.PostgresPort,["Database"]=targets.PostgresDatabase,["RuntimePrincipal"]=targets.RuntimePrincipal,["CredentialHandle"]=request.PostgresCredentialHandle},
            ["Nats"]=new JsonObject{["Url"]=request.NatsUrl,["Account"]=targets.NatsAccount,["CredentialHandle"]=request.NatsCredentialHandle},
            ["Scylla"]=new JsonObject{["Selection"]="NotSelected.FileReplay",["NamespaceClaimed"]=false},
            ["Ledger"]=new JsonObject{["Database"]=targets.PostgresDatabase,["AccountRole"]=request.AccountRole},
            ["Broker"]=new JsonObject{["Endpoint"]=Path.Combine(targets.MutableDirectory,"broker"),["AccountAlias"]=Text(Object(settings["FinancialRecipe"]),"AccountAlias")},
            ["MutableDirectory"]=targets.MutableDirectory,["InputDirectory"]=targets.InputDirectory,["CoverageReceipt"]=coverage?.DeepClone()};
        return new(package,request,targets,source,settings,receipt,history,qualified);
    }
    internal static void CheckFinancial(AcceptedCasePackage package,JsonObject effective,JsonObject preset,JsonObject dataset)
    {
        var state=Object(effective["startingState"]);var execution=Object(effective["executionProfile"]);var resources=Object(effective["resourceProfile"]);var limits=Object(resources["limits"]);
        var recipe=Object(preset["FinancialRecipe"]);var financial=Object(recipe["Limits"]);var funding=Object(preset["CaseData"]!["Funding"]);var risk=Object(preset["StopRiskPolicy"]);
        var recipeDeclarations=(JsonArray)state["normalOwnerCommands"]!;
        if(recipeDeclarations.Count!=1)Fail("BIND.FINANCIAL_RECIPE_UNSUPPORTED","Exactly one explicit normal financial preparation recipe is required.");
        var declared=Parse(package.Resolve(Object(recipeDeclarations[0])).ReadBytes());
        if(CanonicalJson.Hash(declared)!=CanonicalJson.Hash(recipe)||!string.Equals(CanonicalJson.Hash(recipe),Text(preset,"FinancialRecipeSha256"),StringComparison.OrdinalIgnoreCase))Fail("BIND.FINANCIAL_RECIPE","Worker recipe differs from its authored normal-command artifact or canonical identity.");
        Equal(Amount(state,"capital"),Decimal(funding,"InitialCapitalUsd"),"InitialCapitalUsd");Equal(Amount(state,"configuredMarginPerContract"),Decimal(funding,"ExchangeMarginPerContractUsd"),"ConfiguredMargin");
        Equal(Amount(state,"configuredMarginPerContract"),Decimal(preset,"IntradayFuturesMarginPerContractUsd"),"IntradayMargin");
        Equal(Amount(state,"allocatedFundingPerContract"),Decimal(funding,"BackingPerContractUsd"),"BackingPerContractUsd");Equal(Decimal(state,"maximumContracts"),Decimal(funding,"MaximumContracts"),"MaximumContracts");
        Equal(Decimal(state,"maximumContracts"),Decimal(financial,"MaximumContracts"),"FinancialMaximumContracts");Equal(Amount(state,"riskLimit"),Decimal(financial,"MaximumRiskPerTradeUsd"),"MaximumRiskPerTradeUsd");
        Equal(Amount(state,"lossLimit"),Decimal(financial,"MaximumDrawdownUsd"),"MaximumDrawdownUsd");Equal(Amount(state,"configuredMarginPerContract")*Decimal(state,"maximumContracts"),Decimal(financial,"MaximumMarginUsd"),"MaximumMarginUsd");
        Equal(Amount(state,"riskLimit"),Decimal(funding,"MaximumRiskPerTradeUsd"),"FundingMaximumRiskPerTradeUsd");Equal(Fraction(Object(state["riskFraction"])),Decimal(risk,"PerTradeRiskFraction"),"RiskFraction");
        Equal(Decimal(risk,"PerTradeRiskFraction"),Decimal(funding,"PerTradeRiskFraction"),"FundingRiskFraction");
        Equal(Amount(execution,"commissionPerContractSide"),Decimal(preset,"CommissionPerContractSideUsd"),"Commission");Equal(2*Decimal(preset,"CommissionPerContractSideUsd"),Decimal(risk,"RoundTripCommissionUsd"),"RoundTripCommission");
        Equal(Decimal(execution,"slippageTicks"),Decimal(preset,"SlippageTicks"),"Slippage");
        if(Decimal(risk,"ExecutionAllowanceTicks")<2*Decimal(preset,"SlippageTicks"))Fail("BIND.RISK_ALLOWANCE","Explicit stop-risk allowance is smaller than modeled round-trip slippage.");
        Equal(Duration(Object(execution["brokerResponseLatency"])).Ticks,Time(preset,"BrokerResponseLatency").Ticks,"BrokerLatency");Equal(Duration(Object(execution["maximumQuoteAge"])).Ticks,Time(preset,"MaximumQuoteAge").Ticks,"MaximumQuoteAge");
        if(Text(execution,"executionModel")!="IntradayEsVariationMargin.v1"||Text(preset,"FuturesCashPolicy")!=Text(execution,"executionModel")||Text(recipe,"FuturesCashPolicy")!=Text(execution,"executionModel"))Fail("BIND.EXECUTION_UNSUPPORTED","The declared settlement model has no matching normal worker mapping.");
        if((decimal)Time(preset,"PhysicalLifetime").TotalSeconds>Decimal(resources,"totalAttemptPhysicalSeconds")-Decimal(resources,"cleanupReservePhysicalSeconds")||Time(preset,"PhysicalLifetime")<=TimeSpan.Zero||Time(preset,"PhysicalStallBudget")<=TimeSpan.Zero||Time(preset,"SourceReadBudget")<=TimeSpan.Zero||Time(preset,"PhysicalStallBudget")>Duration(Object(limits["noProgressTimeout"]))||Time(preset,"SourceReadBudget")>Duration(Object(limits["ioTimeout"])))Fail("BIND.RESOURCE_BUDGET","Worker budgets exceed their authored resource envelope.");
        Equal(Decimal(limits,"startupCausalReceiptLimit"),Decimal(Object(preset["Resources"]),"StartupCausalReceiptLimit"),"StartupCausalReceiptLimit");
        if(preset["QualificationCase"] is not null||preset["QuoteProjection"] is not null)Fail("BIND.UNSUPPORTED_OPTION","Named qualification switches and an unqualified quote projection policy are unsupported.");
        Equal(Math.Abs(Decimal(Object(preset["CaseData"]!["Lifecycle"]),"SignedQuantity")),Decimal(Object(execution["quantity"]),"value"),"ExecutionQuantity");
        if(Text(Object(execution["quantity"]),"instrument")!=Text(dataset,"Contract")||Text(Object(execution["tickSize"]),"instrument")!=Text(dataset,"Contract"))Fail("BIND.EXECUTION_INSTRUMENT","Execution quantities and tick units must address the selected normal contract.");
        if(Text(Object(preset["CaseData"]!["Lifecycle"]),"StrategyPolicy")!=Text(Object(effective["assertions"]),"targetStrategy")||Text(Object(preset["CaseData"]!["Lifecycle"]),"ExitReason")!=Text(Object(effective["assertions"]),"normalExitCode"))Fail("BIND.LIFECYCLE_MAPPING","Worker qualification must use the authored target strategy and normal exit rule.");
        if(Text(preset,"WorkloadProfile")!=Text(Object(effective["configuration"]),"workloadProfile"))Fail("BIND.WORKLOAD","Workload does not match the resolved reference.");
        EqualInstant(Text(Object(effective["time"]),"admissionUtc"),Text(dataset,"BusinessStartUtc"),"BusinessStartUtc");EqualInstant(Text(Object(effective["time"]),"businessEndExclusiveUtc"),Text(dataset,"BusinessExclusiveEndUtc"),"BusinessExclusiveEndUtc");
        EqualInstant(Text(Object(effective["time"]),"preparationStartUtc"),Text(dataset,"InitialHistoryStartUtc"),"InitialHistoryStartUtc");
        if(Text(dataset,"ValueDate")!=Text(Object(effective["time"]),"firstExchangeDate"))Fail("BIND.VALUE_DATE","Worker date differs from the exchange-date scope.");
        var seed=DateTimeOffset.Parse(Text(preset,"IndicatorSeedAsOfUtc"),CultureInfo.InvariantCulture);var admission=DateTimeOffset.Parse(Text(dataset,"BusinessStartUtc"),CultureInfo.InvariantCulture);
        if(seed.Offset!=TimeSpan.Zero||seed>admission||Text(preset,"IndicatorSeedAvailabilityContract")!="ControlledBarIntervalEnd.v1")Fail("BIND.INDICATOR_SNAPSHOT","The supported source owner requires an explicit causal controlled-bar snapshot, never physical startup time.");
    }
    internal static void CheckSources(AcceptedCasePackage package,JsonObject effective,JsonObject preset,JsonObject dataset,JsonObject payload)
    {
        var sources=((JsonArray)effective["sources"]!).SelectMany(row=>(JsonArray)row!["sources"]!).Select(Object).ToDictionary(row=>Text(row,"id"),StringComparer.Ordinal);
        var legacy=Object(preset["CaseData"]);if(Text(legacy,"Id")!=Text(effective,"caseId"))Fail("BIND.CASE_ID","Normal worker case label must match the accepted portable case.");
        void Route(JsonObject future)
        {
            var warmup=Object(future["Warmup"]);if(Text(Object(future["Definitions"]),"SourceSha256")!=Text(Object(future["OriginalDefinitions"]),"Sha256")||Text(warmup,"SourceSha256")!=Text(Object(future["OriginalWarmup"]),"Sha256")||Text(warmup,"Contract")!=Text(future,"Contract")||Text(warmup,"ProviderSymbol")!=Text(future,"ProviderSymbol")||Number(warmup,"Instrument")!=Number(future,"Instrument")||Number(warmup,"Publisher")!=Number(future,"Publisher"))Fail("BIND.NATIVE_ROUTE_MAPPING","Prepared source provenance and native contract routing must match their exact originals.");
            foreach(var dependency in future["AdditionalWarmup"] as JsonArray??new())
            {var prepared=Object(dependency!["Prepared"]);if(Text(Object(dependency["Original"]),"Sha256")!=Text(prepared,"SourceSha256")||Text(prepared,"Contract")!=Text(future,"Contract")||Number(prepared,"Instrument")!=Number(future,"Instrument")||Number(prepared,"Publisher")!=Number(future,"Publisher"))Fail("BIND.NATIVE_ROUTE_MAPPING","Additional warmup provenance or native routing differs from its pinned original.");}
        }
        Route(dataset);foreach(var companion in (JsonArray)dataset["CompanionFutures"]!)Route(Object(companion));
        var mappings=new Dictionary<string,JsonObject>(StringComparer.Ordinal);
        var selected=((JsonArray)package.Resolve(Object(package.ReadCase()["reference"])).ReadDocument()["enabledComponents"]!).Select(row=>row!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        foreach(var row in payload["SourceMappings"] as JsonArray??new())
        {
            var mapping=Object(row);Only(mapping,"SourceId Target OwnerRole ContractScope");var id=Text(mapping,"SourceId");
            if(!sources.TryGetValue(id,out var source)||!mappings.TryAdd(id,mapping)||!selected.Contains(Text(mapping,"OwnerRole"))||Text(mapping,"ContractScope") is not("ProviderContractIdentity" or "ConsumerApplicability"))Fail("BIND.SOURCE_OWNER","An explicit source owner must identify a selected component, exact declared source and supported scope mapping.");
            JsonObject target;if(Text(mapping,"Target")=="@PortableCalendar")target=Object(effective["time"]!["calendar"]);else target=Pointer(payload,Text(mapping,"Target"));
            var expectedHash=Text(Object(source!["artifact"]),"sha256");var actualHash=target["Sha256"]?.GetValue<string>()??target["sha256"]?.GetValue<string>();
            if(actualHash!=expectedHash)Fail("BIND.SOURCE_OWNER_PIN","The declared normal owner does not consume the exact portable artifact.");
        }
        EqualInstant(Text(legacy,"StartUtc"),Text(dataset,"BusinessStartUtc"),"CaseStartUtc");EqualInstant(Text(legacy,"ExclusiveEndUtc"),Text(dataset,"BusinessExclusiveEndUtc"),"CaseExclusiveEndUtc");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var value in (JsonArray)legacy["Sources"]!)
        {
            var source=Object(value);var id=Text(source,"Id");if(!seen.Add(id))Fail("BIND.SOURCE_MAPPING","Duplicate worker source identity.");if(!sources.TryGetValue(id,out var portable))Fail("BIND.SOURCE_MAPPING","Each normal worker source must have one exact declared source mapping.");
            if(Text(source,"Sha256")!=Text(Object(portable!["artifact"]),"sha256")||Number(source,"Bytes")!=Number(Object(portable["artifact"]),"bytes")||Text(source,"ProducerVersion")!=Text(portable,"producerVersion"))Fail("BIND.SOURCE_MAPPING","Normal worker source identity disagrees with the authored data.");
            if(CanonicalJson.Hash(source["Contracts"])!=CanonicalJson.Hash(portable["contracts"])&&(!mappings.TryGetValue(id,out var scope)||Text(scope,"ContractScope")!="ConsumerApplicability"))Fail("BIND.SOURCE_CONTRACT_SCOPE","Provider identity and consumer applicability require an explicit source owner mapping.");
            EqualInstant(Text(source,"CoverageStartUtc"),Text(Object(portable["coverage"]),"startUtc"),"SourceCoverageStart");EqualInstant(Text(source,"CoverageExclusiveEndUtc"),Text(Object(portable["coverage"]),"endExclusiveUtc"),"SourceCoverageEnd");EqualInstant(Text(source,"AvailableAtUtc"),Text(portable,"availableAtUtc"),"SourceAvailableAt");
        }
        if(sources.Keys.Any(id=>!seen.Contains(id)&&!mappings.ContainsKey(id)))Fail("BIND.SOURCE_MAPPING","An authored source has no normal worker or explicit dedicated owner mapping.");
        var publications=((JsonArray)effective["configuration"]!["parameterPublications"]!).Select(Object).Select(row=>Text(row,"sha256")).ToHashSet(StringComparer.Ordinal);
        if(publications.Count!=1||!publications.Contains(Text(Object(preset["ParameterImport"]),"Sha256")))Fail("BIND.PARAMETER_MAPPING","Normal parameter import is not the exact authored publication artifact.");
    }
    static JsonObject Pointer(JsonObject root,string pointer)
    {
        if(!pointer.StartsWith("/Dataset/",StringComparison.Ordinal)&&!pointer.StartsWith("/Preset/",StringComparison.Ordinal))Fail("BIND.SOURCE_OWNER_TARGET","A source target must address the explicit normal worker payload.");
        JsonNode? current=root;foreach(var segment in pointer[1..].Split('/'))
        {
            if(segment.Length==0||segment.Contains('~'))Fail("BIND.SOURCE_OWNER_TARGET","A canonical simple field pointer is required.");
            current=current is JsonObject obj?obj[segment]:current is JsonArray array&&int.TryParse(segment,NumberStyles.None,CultureInfo.InvariantCulture,out var index)&&index>=0&&index<array.Count?array[index]:null;
        }
        return Object(current);
    }
    internal static JsonObject Parse(byte[] bytes)
    {
        if(bytes.Length is <1 or >33554432)Fail("BIND.JSON_BOUNDS","Bounded adapter metadata is required.");
        try
        {
            var reader=new Utf8JsonReader(bytes,new JsonReaderOptions{MaxDepth=64});var objects=new Stack<HashSet<string>>();
            while(reader.Read())
            {
                if(reader.TokenType==JsonTokenType.StartObject)objects.Push(new(StringComparer.Ordinal));
                else if(reader.TokenType==JsonTokenType.EndObject)objects.Pop();
                else if(reader.TokenType==JsonTokenType.PropertyName&&!objects.Peek().Add(reader.GetString()!))Fail("BIND.JSON_DUPLICATE","Duplicate adapter metadata properties are forbidden.");
            }
            return JsonNode.Parse(bytes) as JsonObject??throw new CaseContractException("BIND.JSON","/workerAdapter","An object payload is required.");
        }
        catch(JsonException){throw new CaseContractException("BIND.JSON","/workerAdapter","Strict JSON adapter metadata is required.");}
    }
    internal static JsonObject Object(JsonNode? node)=>node as JsonObject??throw new CaseContractException("BIND.OBJECT","/workerAdapter","A required object is missing.");
    internal static string Text(JsonObject obj,string key)=>obj[key]?.GetValue<string>()??throw new CaseContractException("BIND.FIELD","/workerAdapter/"+key,"An explicit string is required.");
    internal static long Number(JsonObject obj,string key)
    {
        if(obj[key] is JsonValue value){if(value.TryGetValue<long>(out var number))return number;if(value.TryGetValue<int>(out var integer))return integer;}
        throw new CaseContractException("BIND.FIELD","/workerAdapter/"+key,"An explicit integer is required.");
    }
    static decimal Decimal(JsonObject obj,string key)=>decimal.Parse(obj[key]?.ToJsonString().Trim('"')??throw new CaseContractException("BIND.FIELD","/workerAdapter/"+key,"An explicit decimal is required."),NumberStyles.Number,CultureInfo.InvariantCulture);
    static decimal Amount(JsonObject obj,string key)=>Decimal(Object(obj[key]),"amount");
    static decimal Fraction(JsonObject obj)=>Decimal(obj,"value")/(Text(obj,"unit")=="Percentage"?100:1);
    static TimeSpan Time(JsonObject obj,string key)=>TimeSpan.ParseExact(Text(obj,key),"c",CultureInfo.InvariantCulture);
    static TimeSpan Duration(JsonObject obj)=>Text(obj,"unit") switch{"Milliseconds"=>TimeSpan.FromMilliseconds(Number(obj,"value")),"Seconds"=>TimeSpan.FromSeconds(Number(obj,"value")),_=>throw new CaseContractException("BIND.UNIT","/workerAdapter","Unsupported duration unit.")};
    static void Equal(decimal first,decimal second,string name){if(first!=second)Fail("BIND.FINANCIAL_MAPPING",name+" differs from the authored resolved input.");}
    static void EqualInstant(string first,string second,string name){if(DateTimeOffset.Parse(first,CultureInfo.InvariantCulture)!=DateTimeOffset.Parse(second,CultureInfo.InvariantCulture))Fail("BIND.TIME_MAPPING",name+" differs from the authored causal scope.");}
    internal static string Content(string value)=>value.StartsWith("sha256:",StringComparison.Ordinal)&&RuntimeBindingRequest.Hash(value[7..])?value[7..]:throw new CaseContractException("BIND.CONTENT_ID","/workerAdapter","An exact content-addressed input is required.");
    internal static void Only(JsonObject obj,string names)
    {var allowed=names.Split(' ').ToHashSet(StringComparer.Ordinal);if(obj.Any(pair=>!allowed.Contains(pair.Key)))Fail("BIND.UNKNOWN_FIELD","Unknown worker boundary field: "+string.Join(",",obj.Select(pair=>pair.Key).Where(key=>!allowed.Contains(key))));}
    internal static void Fail(string code,string message)=>throw new CaseContractException(code,"/workerAdapter",message);
}

