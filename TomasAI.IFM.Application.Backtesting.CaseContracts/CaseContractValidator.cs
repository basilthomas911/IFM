using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TomasAI.IFM.Application.Backtesting.CaseContracts;

/// <summary>Bounded strict JSON and the checked-in 2020-12 contract vocabulary. No filesystem, services or executable expressions.</summary>
public static class CaseContractValidator
{
    public const int MaximumDocumentBytes=4*1024*1024;
    public const int MaximumDepth=32;
    static readonly JsonDocumentOptions ParseOptions=new(){AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow,MaxDepth=MaximumDepth};
    public static ValidatedCaseDocument Validate(ReadOnlySpan<byte> utf8,string schemaId="ApplicationBacktestCase.v1")
    {
        if(utf8.Length is <1 or >MaximumDocumentBytes)Fail("JSON.SIZE","","Finite document bound exceeded.");
        if(CaseSchemaCatalog.IsOpaque(schemaId))Fail("SCHEMA.OPAQUE_REQUIRES_BYTE_LOADER","",schemaId);
        try
        {
            _=new UTF8Encoding(false,true).GetString(utf8);
            var reader=new Utf8JsonReader(utf8,new JsonReaderOptions{MaxDepth=MaximumDepth});
            var objects=new Stack<HashSet<string>>();
            while(reader.Read())
            {
                if(reader.TokenType==JsonTokenType.StartObject)objects.Push(new(StringComparer.Ordinal));
                else if(reader.TokenType==JsonTokenType.EndObject)objects.Pop();
                else if(reader.TokenType==JsonTokenType.PropertyName&&!objects.Peek().Add(reader.GetString()!))Fail("JSON.DUPLICATE_MEMBER","",reader.GetString()!);
            }
            var document=JsonNode.Parse(utf8,documentOptions:ParseOptions) as JsonObject;
            if(document is null)Fail("JSON.OBJECT_REQUIRED","",schemaId);
            Check(document,CaseSchemaCatalog.Read(schemaId),"",0);
            Semantic(document!,schemaId);
            return new(schemaId,document!["schemaVersion"]?.GetValue<int>()??1,document);
        }
        catch(CaseContractException){throw;}
        catch(Exception error) when(error is JsonException or DecoderFallbackException or InvalidOperationException or FormatException or OverflowException)
        {throw new CaseContractException("JSON.INVALID","",error.Message);}
    }
    public static ValidatedCaseDocument Validate(JsonObject value,string schemaId="ApplicationBacktestCase.v1")
        =>Validate(JsonSerializer.SerializeToUtf8Bytes(value),schemaId);
    static void Check(JsonNode? value,JsonObject rule,string path,int depth)
    {
        if(depth>MaximumDepth)Fail("JSON.DEPTH",path,"Finite depth exceeded.");
        if(rule["$ref"] is {} reference)
        {
            var name=reference.GetValue<string>();
            if(!name.EndsWith(".schema.json",StringComparison.Ordinal))Fail("SCHEMA.REFERENCE",path,name);
            Check(value,CaseSchemaCatalog.Read(name[..^12]),path,depth+1);
        }
        if(rule["not"] is JsonObject excluded&&Matches(value,excluded,path,depth))Fail("SCHEMA.NOT",path,"Excluded shape.");
        foreach(var (keyword,required) in new[]{("oneOf",1),("anyOf",-1)})
            if(rule[keyword] is JsonArray branches)
            {
                var count=branches.OfType<JsonObject>().Count(branch=>Matches(value,branch,path,depth));
                if(required==1?count!=1:count==0)Fail("SCHEMA."+keyword.ToUpperInvariant(),path,"No unique permitted shape.");
            }
        if(rule["const"] is {} constant&&!JsonNode.DeepEquals(value,constant))Fail("SCHEMA.CONST",path,"Pinned value differs.");
        if(rule["enum"] is JsonArray allowed&&!allowed.Any(item=>JsonNode.DeepEquals(item,value)))Fail("SCHEMA.ENUM",path,"Unknown value.");
        if(rule["type"] is {} type)
        {
            var kind=type.GetValue<string>();
            var valid=kind switch
            {
                "object"=>value is JsonObject,"array"=>value is JsonArray,
                "string"=>value is JsonValue s&&s.TryGetValue<string>(out _),
                "integer"=>value is JsonValue i&&i.TryGetValue<long>(out _),
                "boolean"=>value is JsonValue b&&b.TryGetValue<bool>(out _),_=>false
            };
            if(!valid)Fail("SCHEMA.TYPE",path,kind);
        }
        if(value is JsonObject obj)
        {
            var properties=rule["properties"] as JsonObject;
            if(rule["required"] is JsonArray needed)
                foreach(var field in needed.Select(item=>item!.GetValue<string>()))if(!obj.ContainsKey(field))Fail("SCHEMA.REQUIRED",path+"/"+Escape(field),"Missing required field.");
            if(rule["maxProperties"] is {} maximum&&obj.Count>maximum.GetValue<int>())Fail("SCHEMA.OBJECT_BOUND",path,"Too many fields.");
            foreach(var (key,child) in obj)
            {
                if(properties?[key] is JsonObject childRule)Check(child,childRule,path+"/"+Escape(key),depth+1);
                else if(rule["additionalProperties"] is JsonValue extra&&extra.TryGetValue<bool>(out var permits)&&!permits)Fail("SCHEMA.UNKNOWN_FIELD",path+"/"+Escape(key),"Unknown field.");
            }
        }
        if(value is JsonArray array)
        {
            if(rule["minItems"] is {} lo&&array.Count<lo.GetValue<int>()||rule["maxItems"] is {} hi&&array.Count>hi.GetValue<int>())Fail("SCHEMA.ARRAY_BOUND",path,"Collection outside bounds.");
            if(rule["items"] is JsonObject itemRule)for(var n=0;n<array.Count;n++)Check(array[n],itemRule,path+"/"+n,depth+1);
        }
        if(value is JsonValue scalar&&scalar.TryGetValue<string>(out var text))
        {
            if(rule["minLength"] is {} lo&&text.Length<lo.GetValue<int>()||rule["maxLength"] is {} hi&&text.Length>hi.GetValue<int>())Fail("SCHEMA.STRING_BOUND",path,"String outside bounds.");
            if(rule["pattern"] is {} pattern&&!Regex.IsMatch(text,pattern.GetValue<string>(),RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)))Fail("SCHEMA.PATTERN",path,"String pattern differs.");
            if(rule["format"] is {} format)
            {
                var valid=format.GetValue<string>() switch
                {
                    "date"=>DateOnly.TryParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
                    "date-time"=>IsUtcTimestamp(text),
                    "decimal-text"=>decimal.TryParse(text,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out _),_=>false
                };
                if(!valid)Fail("SCHEMA.FORMAT",path,"Invalid exact value or units.");
            }
        }
        if(value is JsonValue number&&number.TryGetValue<long>(out var nvalue))
            if(rule["minimum"] is {} lo&&nvalue<lo.GetValue<long>()||rule["maximum"] is {} hi&&nvalue>hi.GetValue<long>())Fail("SCHEMA.NUMERIC_BOUND",path,"Number outside bounds.");
    }
    static bool Matches(JsonNode? value,JsonObject rule,string path,int depth)
    {try{Check(value,rule,path,depth+1);return true;}catch(CaseContractException){return false;}}
    static void Semantic(JsonObject root,string schemaId)
    {
        Visit(root,"");
        if(schemaId is "ReferenceManifest.v1" or "ConfigurationBaseline.v1"&&root["configuration"]!["parameterPublications"] is JsonArray publications)
            RequireCodecs(publications,new[]{"MessagePack.ParameterImport.v1","Json.NormalParameterPublications.v1"},"/configuration/parameterPublications");
        if(schemaId=="StartingState.v1")RequireCodecs(root["normalOwnerCommands"]!.AsArray(),new[]{"Json.NormalFinancialRecipe.v1"},"/normalOwnerCommands");
        if(schemaId=="ExecutionProfile.v1")RequireCodecs(root["policyPublications"]!.AsArray(),new[]{"MessagePack.ParameterImport.v1","Json.NormalParameterPublications.v1"},"/policyPublications");
        if(schemaId=="HarnessProfiles.v1"&&root.Count==0)Fail("CASE.HARNESS_PROFILE_EMPTY","/harnessProfiles","At least one explicit harness profile descriptor required.");
        if(schemaId=="ApplicationBacktestCase.v1")
        {
            foreach(var (field,expected) in new Dictionary<string,string>{{"reference","ReferenceManifest.v1"},{"capabilityRegistry","CapabilityRegistry.v1"},{"configurationBaseline","ConfigurationBaseline.v1"},{"startingState","StartingState.v1"},{"executionProfile","ExecutionProfile.v1"},{"resourceProfile","ResourceProfile.v1"},{"assertions","Assertions.v1"}})
                if(root[field]!["schemaId"]!.GetValue<string>()!=expected)Fail("CASE.ROLE_SCHEMA","/"+field,"Required role schema differs.");
            foreach(var source in root["sources"]!.AsArray())if(source!["schemaId"]!.GetValue<string>()!="SourcesManifest.v1")Fail("CASE.ROLE_SCHEMA","/sources","Source manifest schema required.");
            if(root["workerAdapter"] is {} worker&&worker["schemaId"]!.GetValue<string>()!="ReplayWorkerAdapter.v1")Fail("CASE.ROLE_SCHEMA","/workerAdapter","Typed replay worker adapter wrapper required.");
            if(root["orchestrationProfile"] is {} orchestration&&orchestration["schemaId"]!.GetValue<string>()!="OrchestrationProfile.v1")Fail("CASE.ROLE_SCHEMA","/orchestrationProfile","Orchestration profile schema required.");
            if(root["reusablePreparation"] is JsonArray preparations)foreach(var preparation in preparations)
                if(preparation!["schemaId"]!.GetValue<string>()!="ReusablePreparation.v1")Fail("CASE.ROLE_SCHEMA","/reusablePreparation","Reusable preparation schema required.");
            if(root["harnessProfiles"] is JsonObject profiles&&profiles.Count==0)Fail("CASE.HARNESS_PROFILE_EMPTY","/harnessProfiles","At least one explicit harness profile descriptor required.");
            var time=root["time"]!.AsObject();
            if(time["calendar"]!["schemaId"]!.GetValue<string>()!="Json.CmeCalendar.v1")Fail("CASE.ROLE_SCHEMA","/time/calendar","Explicit CME calendar source contract required.");var start=Utc(time["preparationStartUtc"]);var admission=Utc(time["admissionUtc"]);var end=Utc(time["businessEndExclusiveUtc"]);
            if(start>=admission||admission>=end)Fail("CASE.TIME_ORDER","/time","Preparation < admission < exclusive end is required.");
            if(string.CompareOrdinal(time["firstExchangeDate"]!.GetValue<string>(),time["lastExchangeDate"]!.GetValue<string>())>0)Fail("CASE.DATE_ORDER","/time","Exchange date order differs.");
            var zone=time["timezone"]!.GetValue<string>();
            if(!TimeZoneInfo.TryConvertIanaIdToWindowsId(zone,out _))Fail("CASE.IANA_TIMEZONE","/time/timezone","Known IANA timezone required.");
            if(time["indicatorSeedAsOfUtc"] is {} seed&&(Utc(seed)>admission||Utc(seed)<start))Fail("CASE.SEED_CUT","/time/indicatorSeedAsOfUtc","Causal seed cut outside preparation.");
            if(time.ContainsKey("indicatorSeedAsOfUtc")!=time.ContainsKey("indicatorSeedAvailabilityContract"))Fail("CASE.SEED_CONTRACT","/time","Both explicit seed fields required together.");
            if(root["casePurpose"]!.GetValue<string>()!="Regression"&&root.ContainsKey("orchestrationProfile"))Fail("CASE.HAPPY_FAULTS","/orchestrationProfile","Only regression cases may declare faults.");
            if(root["evidenceKind"]!.GetValue<string>()!=root["provenance"]!["classification"]!.GetValue<string>())Fail("CASE.EVIDENCE_CLASS","/provenance","Overall evidence classification and provenance must agree.");
            if(root["evidenceKind"]!.GetValue<string>()=="Recorded"&&time["indicatorSeedAvailabilityContract"]?.GetValue<string>()=="ControlledBarIntervalEnd.v1")Fail("CASE.EVIDENCE_CLASS","/time/indicatorSeedAvailabilityContract","Controlled availability requires SyntheticControlled evidence.");
            Unique(root["featuresUnderTest"]!["features"]!.AsArray(),"id","/featuresUnderTest/features");
        }
        if(schemaId=="StartingState.v1")
        {
            decimal Amount(string field)=>decimal.Parse(root[field]!["amount"]!.GetValue<string>(),CultureInfo.InvariantCulture);
            foreach(var (field,role) in new Dictionary<string,string>{{"capital","Capital"},{"configuredMarginPerContract","ConfiguredEmulatorMargin"},{"allocatedFundingPerContract","AllocatedFunding"},{"riskLimit","RiskLimit"},{"lossLimit","LossLimit"}})
                if(root[field]!["financialRole"]!.GetValue<string>()!=role||Amount(field)<=0)Fail("FINANCIAL.INPUT_ROLE_OR_SIGN","/"+field,"Positive exact USD input with matching financial role required.");
            if(root["riskFraction"]!["unit"]!.GetValue<string>() is not("Fraction" or "Percentage")||decimal.Parse(root["riskFraction"]!["value"]!.GetValue<string>(),CultureInfo.InvariantCulture)<=0)Fail("FINANCIAL.RISK_RATIO","/riskFraction","Risk uses a positive bounded fraction or percentage, never a funding multiplier.");
            if(root["configuredMarginPerContract"]!["financialRole"]!.GetValue<string>()!="ConfiguredEmulatorMargin"
                ||root["allocatedFundingPerContract"]!["financialRole"]!.GetValue<string>()!="AllocatedFunding")Fail("FINANCIAL.MARGIN_ROLE","","Configured emulator margin is distinct from external exchange observations.");
            var multiplier=root["fundingMultiplier"]!;
            if(multiplier["unit"]!.GetValue<string>()!="Multiplier"||decimal.Parse(multiplier["value"]!.GetValue<string>(),CultureInfo.InvariantCulture)<=0
                ||Amount("allocatedFundingPerContract")!=Amount("configuredMarginPerContract")*decimal.Parse(multiplier["value"]!.GetValue<string>(),CultureInfo.InvariantCulture))Fail("FINANCIAL.FUNDING_ARITHMETIC","","Allocated funding must equal configured margin times explicit multiplier.");
        }
        if(schemaId=="ExecutionProfile.v1")
        {
            foreach(var (field,role,allowZero) in new[]{("commissionPerContractSide","Fee",true),("pointValue","PointValue",false)})
            {
                var amount=decimal.Parse(root[field]!["amount"]!.GetValue<string>(),CultureInfo.InvariantCulture);
                if(root[field]!["financialRole"]!.GetValue<string>()!=role||(allowZero?amount<0:amount<=0))Fail("EXECUTION.MONEY_ROLE_OR_SIGN","/"+field,"Exact fee/point value role and sign required.");
            }
            var tick=root["tickSize"]!;var quantity=root["quantity"]!;
            if(tick["type"]!.GetValue<string>()!="Decimal"||tick["unit"]!.GetValue<string>()!="PricePoints"||decimal.Parse(tick["value"]!.GetValue<string>(),CultureInfo.InvariantCulture)<=0
                ||quantity["type"]!.GetValue<string>()!="Integer"||quantity["unit"]!.GetValue<string>()!="Contracts"||quantity["value"]!.GetValue<long>()==0||tick["instrument"]!.GetValue<string>()!=quantity["instrument"]!.GetValue<string>())Fail("EXECUTION.QUANTITY_TICK_IDENTITY","","Positive price tick and nonzero contract quantity need the same instrument identity.");
        }
        if(schemaId=="ReferenceManifest.v1")
        {
            var identity=root["sourceIdentity"]!;var scope=identity["acceptanceScope"]!.GetValue<string>();var codec=identity["modifications"]!["schemaId"]!.GetValue<string>();
            if(scope=="SourceAndComponentQualified"&&codec!="Json.ReferenceIdentityInventory.v1"||scope=="W01CompatibilityOnly"&&codec!="Json.W01IdentityInventory.v1")
                Fail("REFERENCE.SCOPE_IDENTITY_CODEC","/sourceIdentity/modifications/schemaId","Reference-stage identity must use its matching preserved inventory contract.");
            Unique(root["runtimeVersions"]!.AsArray(),"role","/runtimeVersions");
            var enabled=root["enabledComponents"]!.AsArray().Select(row=>row!.GetValue<string>()).ToArray();
            if(enabled.Distinct(StringComparer.Ordinal).Count()!=enabled.Length)Fail("VALUE.DUPLICATE_ID","/enabledComponents","Duplicate enabled component identity.");
        }
        if(schemaId=="MetricsProfile.v1")
        {
            Unique(root["metrics"]!.AsArray(),"id","/metrics");
            foreach(var metric in root["metrics"]!.AsArray())
            {
                var unit=metric!["unit"]!.GetValue<string>();
                if(unit=="USD"&&(metric["currency"] is null||metric["financialRole"] is null))Fail("METRICS.MONEY_ROLE","/metrics","USD metric requires exact currency and financial role.");
                if(unit is "PricePoints" or "Ticks" or "Nanounits" or "Contracts"&&(metric["instrument"] is null||metric["multiplier"] is null||metric["quantityUnit"] is null))Fail("METRICS.INSTRUMENT_UNITS","/metrics","Instrument metrics require instrument, multiplier and per-contract or weighted units.");
                if(metric["multiplier"] is {} multiplier&&decimal.Parse(multiplier.GetValue<string>(),CultureInfo.InvariantCulture)<=0)Fail("METRICS.MULTIPLIER","/metrics","Positive instrument multiplier required.");
            }
        }
        if(schemaId=="OrchestrationProfile.v1")
        {
            foreach(var action in root["actions"]!.AsArray())
            {
                var trigger=action!["trigger"]!.AsObject();var kind=trigger["kind"]!.GetValue<string>();
                var fields=kind switch{"PhaseTransition"=>new[]{"phase"},"SourceOrdinal"=>new[]{"sourceRole","ordinal"},"BusinessCut"=>new[]{"utc"},"AdapterBoundary"=>new[]{"boundary"},"PhysicalElapsed"=>new[]{"duration"},_=>Array.Empty<string>()};
                if(fields.Any(field=>trigger[field] is null)||trigger.Any(pair=>pair.Key is not("kind" or "edge")&&!fields.Contains(pair.Key,StringComparer.Ordinal)))Fail("ORCHESTRATION.TRIGGER_PAYLOAD","/actions","Trigger requires exactly its declared typed payload.");
                if(trigger["duration"] is {} duration&&duration["value"]!.GetValue<int>()<=0)Fail("ORCHESTRATION.POSITIVE_DURATION","/actions","Physical trigger duration must be positive.");
            }
        }
        if(schemaId=="MetricsProfile.v1"&&root["periods"]!.AsArray().Select(v=>v!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count()!=3)Fail("METRICS.PERIODS","/periods","Daily, Monthly and WholeRun are distinct required periods.");
        if(schemaId=="ResourceProfile.v1")
        {
            if(root["metricsProfile"]!["schemaId"]!.GetValue<string>()!="MetricsProfile.v1")Fail("CASE.ROLE_SCHEMA","/metricsProfile","Metrics profile schema required.");
            foreach(var field in new[]{"phaseTimeout","ioTimeout","noProgressTimeout","cleanupTimeout","joinTimeout"})
                if(root["limits"]![field]!["value"]!.GetValue<int>()<=0)Fail("RESOURCE.POSITIVE_TIMEOUT","/limits/"+field,"Positive finite timeout required.");
            if(root["fixturePreparationBudget"]!["value"]!.GetValue<int>()<=0)Fail("RESOURCE.POSITIVE_TIMEOUT","/fixturePreparationBudget","Positive finite timeout required.");
        }
        if(schemaId=="ResourceProfile.v1"&&root["cleanupReservePhysicalSeconds"]!.GetValue<int>()>=root["totalAttemptPhysicalSeconds"]!.GetValue<int>())Fail("RESOURCE.CLEANUP_RESERVE","","Cleanup reserve must be smaller than total.");
        if(schemaId=="Assertions.v1")
        {
            Unique(root["assertions"]!.AsArray(),"id","/assertions");
            Unique(root["evidenceRoles"]!.AsArray(),"role","/evidenceRoles");
            var evidenceRoles=root["evidenceRoles"]!.AsArray().Select(role=>role!["role"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            foreach(var assertion in root["assertions"]!.AsArray())
            {
                if(!assertion!["sourceRoles"]!.AsArray().Any(role=>role!.GetValue<string>()==assertion["actual"]!["sourceRole"]!.GetValue<string>()))Fail("ASSERTION.SOURCE_ROLE","/assertions","Actual source must be declared among authoritative source roles.");
                if(assertion["sourceRoles"]!.AsArray().Any(role=>!evidenceRoles.Contains(role!.GetValue<string>())))Fail("ASSERTION.EVIDENCE_ROLE","/assertions","Authoritative witness role requires a declared read-only evidence owner; runtime support remains Pending.");
                var comparator=assertion["comparator"]!.GetValue<string>();
                var tolerance=assertion["tolerance"];var expected=assertion["expected"]!;
                if(comparator=="Exact"&&tolerance is not null||comparator!="Exact"&&tolerance is null)Fail("ASSERTION.TOLERANCE_REQUIRED","/assertions","Comparator and tolerance disagree.");
                if(assertion["operator"]!.GetValue<string>()=="WithinTolerance"&&comparator=="Exact")Fail("ASSERTION.TOLERANCE_REQUIRED","/assertions","WithinTolerance requires numeric tolerance.");
                if(tolerance is not null)
                {
                    if(expected["type"]!.GetValue<string>() is not("Decimal" or "Integer")||tolerance["type"]!.GetValue<string>()!=expected["type"]!.GetValue<string>()
                        ||tolerance["unit"]!.GetValue<string>()!=expected["unit"]!.GetValue<string>()||!JsonNode.DeepEquals(tolerance["instrument"],expected["instrument"])
                        ||!JsonNode.DeepEquals(tolerance["currency"],expected["currency"])||!JsonNode.DeepEquals(tolerance["financialRole"],expected["financialRole"]))Fail("ASSERTION.TOLERANCE_UNIT","/assertions","Tolerance must match numeric operand type, unit and identity.");
                    var amount=tolerance["type"]!.GetValue<string>()=="Decimal"?decimal.Parse(tolerance["value"]!.GetValue<string>(),CultureInfo.InvariantCulture):tolerance["value"]!.GetValue<long>();
                    if(amount<0)Fail("ASSERTION.TOLERANCE_SIGN","/assertions","Tolerance cannot be negative.");
                }
            }
        }
        if(schemaId=="SourcesManifest.v1")Unique(root["sources"]!.AsArray(),"id","/sources");
        if(schemaId=="CapabilityRegistry.v1")Unique(root["components"]!.AsArray(),"id","/components");
        if(schemaId=="OrchestrationProfile.v1")Unique(root["actions"]!.AsArray(),"id","/actions");
    }
    static void Visit(JsonNode? value,string path)
    {
        if(value is JsonArray array){for(var i=0;i<array.Count;i++)Visit(array[i],path+"/"+i);return;}
        if(value is not JsonObject obj)return;
        if(obj["classification"]?.GetValue<string>()=="Recorded"&&obj["transformations"] is JsonArray transformed&&transformed.Count>0)Fail("SOURCE.TRANSFORMED_CLASSIFICATION",path,"Transformed source provenance cannot claim Recorded.");
        if(obj["availabilityModel"]?.GetValue<string>()=="ControlledBarIntervalEnd.v1"&&obj["provenance"]?["classification"]?.GetValue<string>()!="SyntheticControlled")Fail("SOURCE.CONTROLLED_AVAILABILITY_CLASSIFICATION",path,"Controlled availability requires SyntheticControlled source provenance.");
        if(obj.ContainsKey("schemaId")&&obj.ContainsKey("sha256")&&obj.ContainsKey("role"))
        {
            if(obj["contentId"] is {} content&&content.GetValue<string>()!="sha256:"+obj["sha256"]!.GetValue<string>())Fail("DESCRIPTOR.CONTENT_ID",path,"Content address differs from accepted bytes hash.");
            var id=obj["schemaId"]!.GetValue<string>();
            if(!CaseSchemaCatalog.IsKnown(id))Fail("DESCRIPTOR.UNKNOWN_SCHEMA",path+"/schemaId",id);
            var match=Regex.Match(id,@"\.v(\d+)$",RegexOptions.CultureInvariant);
            if(!match.Success||int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture)!=obj["schemaVersion"]!.GetValue<int>())Fail("DESCRIPTOR.VERSION",path,"Schema identity and version differ.");
        }
        if(obj["type"] is JsonValue type&&type.TryGetValue<string>(out var name)&&obj.ContainsKey("unit")&&obj.ContainsKey("value"))
        {
            var v=obj["value"];var valid=name switch
            {
                "Decimal"=>v is JsonValue d&&d.TryGetValue<string>(out var text)&&decimal.TryParse(text,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out _),
                "Integer"=>v is JsonValue i&&i.TryGetValue<long>(out _),"String"=>v is JsonValue s&&s.TryGetValue<string>(out _),
                "Boolean"=>v is JsonValue b&&b.TryGetValue<bool>(out _),"Timestamp"=>v is JsonValue t&&t.TryGetValue<string>(out var timestamp)&&IsUtcTimestamp(timestamp),
                "Descriptor"=>v is JsonObject descriptor&&descriptor.ContainsKey("sha256"),"Array"=>v is JsonArray,_=>false
            };
            if(!valid)Fail("VALUE.TYPE",path,"Typed operand value differs from declared type.");
            if(name=="Decimal"&&!Regex.IsMatch(v!.GetValue<string>(),@"^-?(0|[1-9][0-9]{0,27})(\.[0-9]{1,28})?$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)))Fail("VALUE.DECIMAL_TEXT",path,"Canonical exact decimal text required.");
            var declaredUnit=obj["unit"]!.GetValue<string>();
            var expectedType=declaredUnit switch
            {
                "USD" or "Fraction" or "Percentage" or "Multiplier" or "PricePoints"=>"Decimal",
                "Contracts" or "Ticks" or "Nanounits" or "Milliseconds" or "Seconds" or "Bytes" or "Items" or "Count"=>"Integer",
                "UtcTimestamp"=>"Timestamp","Boolean"=>"Boolean","Text"=>"String",_=>""
            };
            if(name is not("Descriptor" or "Array")&&name!=expectedType||name is "Descriptor" or "Array"&&declaredUnit!="Count")Fail("VALUE.UNIT_TYPE",path,"Unit and exact typed operand differ.");
            if(obj["unit"]!.GetValue<string>()=="USD"&&(!obj.ContainsKey("currency")||!obj.ContainsKey("financialRole")))Fail("VALUE.MONEY_ROLE",path,"Money requires currency and financial role.");
        }
        if(obj.ContainsKey("value")&&obj["unit"] is JsonValue ratioUnit&&ratioUnit.TryGetValue<string>(out var ratioKind)&&ratioKind is "Fraction" or "Percentage" or "Multiplier"&&obj["value"] is JsonValue ratioValue&&ratioValue.TryGetValue<string>(out var ratioText)&&decimal.TryParse(ratioText,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var ratio))
            if(ratio<0||ratioKind=="Fraction"&&ratio>1||ratioKind=="Percentage"&&ratio>100)Fail("VALUE.RATIO_RANGE",path,"Ratio range differs from its explicit unit.");
        if(obj.ContainsKey("type")&&obj["unit"] is JsonValue instrumentUnit&&instrumentUnit.TryGetValue<string>(out var instrumentKind)&&instrumentKind is "Contracts" or "PricePoints" or "Ticks" or "Nanounits"&&!obj.ContainsKey("instrument"))Fail("VALUE.INSTRUMENT_REQUIRED",path,"Instrument-specific quantity/price unit requires identity.");
        if(obj.ContainsKey("startUtc")&&obj.ContainsKey("endExclusiveUtc")&&Utc(obj["startUtc"])>=Utc(obj["endExclusiveUtc"]))Fail("VALUE.INTERVAL",path,"Half-open interval must be positive.");
        foreach(var (key,child) in obj)Visit(child,path+"/"+Escape(key));
    }
    static void RequireCodecs(JsonArray descriptors,string[] allowed,string path)
    {foreach(var descriptor in descriptors)if(!allowed.Contains(descriptor!["schemaId"]!.GetValue<string>(),StringComparer.Ordinal))Fail("ROLE.PAYLOAD_CODEC",path,"Declared normal-owner payload codec differs from its semantic role.");}
    static bool IsUtcTimestamp(string text)=>Regex.IsMatch(text,@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|\+00:00)$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100))
        &&DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.None,out var instant)&&instant.Offset==TimeSpan.Zero;
    static DateTimeOffset Utc(JsonNode? value)=>DateTimeOffset.Parse(value!.GetValue<string>(),CultureInfo.InvariantCulture);
    static void Unique(JsonArray rows,string key,string path)
    {var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var row in rows)if(!seen.Add(row![key]!.GetValue<string>()))Fail("VALUE.DUPLICATE_ID",path,"Duplicate identity.");}
    static string Escape(string field)=>field.Replace("~","~0",StringComparison.Ordinal).Replace("/","~1",StringComparison.Ordinal);
    static void Fail(string code,string path,string message)=>throw new CaseContractException(code,path,message);
}
