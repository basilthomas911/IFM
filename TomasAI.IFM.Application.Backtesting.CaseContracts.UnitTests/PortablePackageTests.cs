using System.Security.Cryptography;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed class PortablePackageTests
{
    [Fact] public async Task Accepted_bytes_are_detached_and_resolution_is_deterministic_and_provisional()
    {
        using var fixture=new PackageFixture();using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root);
        var first=new CasePackageResolver().Resolve(accepted);File.WriteAllText(Path.Combine(fixture.Root,"case.json"),"tampered");
        foreach(var file in Directory.GetFiles(fixture.Root,"*.payload"))File.WriteAllText(file,"tampered");
        Assert.Equal(first.Sha256,new CasePackageResolver().Resolve(accepted).Sha256);Assert.False(first.CoverageValidated);Assert.Equal("SchemaReady",first.Status);
        var bytes=accepted.Artifacts[0].ReadBytes();bytes[0]^=255;Assert.NotEqual(bytes,accepted.Artifacts[0].ReadBytes());
        var doc=first.ReadDocument();doc["caseId"]="changed";Assert.NotEqual(CanonicalJson.Hash(doc),first.Sha256);Assert.NotEmpty(first.Origins);
    }
    [Fact] public async Task Tampered_content_is_rejected_before_resolution()
    {
        using var fixture=new PackageFixture();File.AppendAllText(Path.Combine(fixture.Root,"reference.payload")," ");
        await Assert.ThrowsAsync<CaseContractException>(()=>new PortableCasePackageLoader().LoadAsync(fixture.Root));
    }
    [Theory][InlineData("../escape")][InlineData("C:/escape")][InlineData("sub\\escape")][InlineData("NUL.json")][InlineData("x/./y")]
    public async Task Unsafe_paths_are_rejected(string path)
    {
        using var fixture=new PackageFixture();fixture.Case["reference"]!["path"]=path;fixture.Save();
        await Assert.ThrowsAsync<CaseContractException>(()=>new PortableCasePackageLoader().LoadAsync(fixture.Root));
    }
    [Fact] public async Task Exact_hash_override_reports_origin_and_difference_and_stale_hash_fails()
    {
        using var fixture=new PackageFixture();var prior=fixture.Case["time"]!["businessEndExclusiveUtc"]!;
        fixture.Case["overrides"]=new JsonArray(new JsonObject{["category"]="TimeInterval",["target"]="/time/businessEndExclusiveUtc",["expectedSha256"]=CanonicalJson.Hash(prior),["value"]=new JsonObject{["type"]="Timestamp",["unit"]="UtcTimestamp",["value"]="2026-11-04T14:40:00Z"},["reason"]="Authored interval"});fixture.Save();
        using(var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root)){var resolved=new CasePackageResolver().Resolve(accepted);Assert.Contains(resolved.Differences,row=>row.Pointer=="/time/businessEndExclusiveUtc");}
        fixture.Case["overrides"]![0]!["expectedSha256"]=new string('0',64);fixture.Save();using var stale=await new PortableCasePackageLoader().LoadAsync(fixture.Root);
        Assert.Equal("PKG.OVERRIDE_OLD_MISMATCH",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(stale)).Code);
    }
    [Fact] public async Task Required_component_cycles_are_rejected_even_when_coverage_is_pending()
    {
        using var fixture=new PackageFixture();fixture.Registry["components"]![0]!["requiredDependencies"]=new JsonArray("MarketOutlook");fixture.RepinRegistry();
        using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root);Assert.Equal("PKG.COMPONENT_CYCLE",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(accepted)).Code);
    }
    [Fact] public async Task Explicit_CAS_identity_is_verified_and_never_uses_environment_fallback()
    {
        using var fixture=new PackageFixture();var descriptor=(JsonObject)fixture.Case["reference"]!;var hash=descriptor["sha256"]!.GetValue<string>();
        var store=Path.Combine(fixture.Root,"cas");Directory.CreateDirectory(store);File.Copy(Path.Combine(fixture.Root,"reference.payload"),Path.Combine(store,hash));descriptor.Remove("path");descriptor["contentId"]="sha256:"+hash;fixture.Save();
        await Assert.ThrowsAsync<CaseContractException>(()=>new PortableCasePackageLoader().LoadAsync(fixture.Root));
        using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root,contentStoreRoot:store);Assert.False(new CasePackageResolver().Resolve(accepted).CoverageValidated);
    }
    [Fact] public async Task Reason_text_cannot_disable_normal_consumers()
    {
        using var fixture=new PackageFixture();var baseline=fixture.ReadPinned("configurationBaseline");baseline["configuration"]!["rawFuturesStorageEnabled"]=false;baseline["policyDifferenceReason"]="Named variant";fixture.Pin("configurationBaseline","configuration","ConfigurationBaseline.v1",baseline);
        using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root);Assert.Equal("PKG.ACTIVATION_VARIANT",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(accepted)).Code);
    }
    [Fact] public async Task Overlapping_overrides_are_rejected()
    {
        using var fixture=new PackageFixture();var previous=fixture.Case["time"]!["businessEndExclusiveUtc"]!;
        JsonObject Operation(string target)=>new(){["category"]="TimeInterval",["target"]=target,["expectedSha256"]=CanonicalJson.Hash(previous),["value"]=new JsonObject{["type"]="Timestamp",["unit"]="UtcTimestamp",["value"]="2026-11-04T14:40:00Z"},["reason"]="Authored interval"};
        fixture.Case["overrides"]=new JsonArray(Operation("/time/businessEndExclusiveUtc"),Operation("/time/businessEndExclusiveUtc"));fixture.Save();
        using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root);Assert.Equal("PKG.OVERRIDE_CONFLICT",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(accepted)).Code);
    }
    [Theory][InlineData(false)][InlineData(true)] public async Task Arrays_require_whole_replacement(bool partial)
    {
        using var fixture=new PackageFixture();fixture.Case["overrides"]=new JsonArray(new JsonObject{["category"]="Assertions",["target"]=partial?"/assertions/allowedNoTradeRuleCodes/0":"/assertions/allowedNoTradeRuleCodes",["expectedSha256"]=CanonicalJson.Hash(new JsonArray()),["value"]=new JsonObject{["type"]="Array",["unit"]="Count",["value"]=new JsonArray(new JsonObject{["type"]="String",["unit"]="Text",["value"]="NO_TRADE.WAIT"})},["reason"]="Authored permitted result"});fixture.Save();
        using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root);
        if(partial)Assert.Equal("PKG.OVERRIDE_TARGET",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(accepted)).Code);
        else Assert.Equal("NO_TRADE.WAIT",new CasePackageResolver().Resolve(accepted).ReadDocument()["assertions"]!["allowedNoTradeRuleCodes"]![0]!.GetValue<string>());
    }
    [Fact] public async Task Transitive_byte_budget_cannot_be_exceeded_by_parents()
    {
        using var fixture=new PackageFixture();await Assert.ThrowsAsync<CaseContractException>(()=>new PortableCasePackageLoader(new(8192,8192,256,32)).LoadAsync(fixture.Root));
    }
    [Fact] public void Canonical_json_ignores_object_order_but_keeps_array_order()
    {
        Assert.Equal(CanonicalJson.Hash(JsonNode.Parse("{\"a\":1,\"b\":2}")),CanonicalJson.Hash(JsonNode.Parse("{\"b\":2,\"a\":1}")));
        Assert.NotEqual(CanonicalJson.Hash(JsonNode.Parse("[1,2]")),CanonicalJson.Hash(JsonNode.Parse("[2,1]")));
    }
    [Fact] public async Task Foreign_case_assertions_and_duplicate_sources_are_rejected()
    {
        using var fixture=new PackageFixture();var assertions=fixture.ReadPinned("assertions");assertions["assertions"]![0]!["caseId"]="foreign";fixture.Pin("assertions","assertions","Assertions.v1",assertions);
        using(var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root))Assert.Equal("PKG.ASSERTION_CASE",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(accepted)).Code);
        assertions["assertions"]![0]!["caseId"]="example";fixture.Pin("assertions","assertions","Assertions.v1",assertions);
        ((JsonArray)fixture.Case["sources"]!).Add(fixture.Case["sources"]![0]!.DeepClone());fixture.Save();
        using var duplicated=await new PortableCasePackageLoader().LoadAsync(fixture.Root);Assert.Equal("PKG.SOURCE_IDENTITY",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(duplicated)).Code);
    }
    [Fact] public async Task Unselected_optional_dependency_cycles_are_rejected()
    {
        using var fixture=new PackageFixture();var extra=(JsonObject)fixture.Registry["components"]![0]!.DeepClone();extra["id"]="unused";extra["optionalDependencies"]=new JsonArray(new JsonObject{["id"]="unused",["condition"]="Pending"});((JsonArray)fixture.Registry["components"]!).Add(extra);fixture.RepinRegistry();
        using var accepted=await new PortableCasePackageLoader().LoadAsync(fixture.Root);Assert.Equal("PKG.COMPONENT_CYCLE",Assert.Throws<CaseContractException>(()=>new CasePackageResolver().Resolve(accepted)).Code);
    }
    [Fact] public async Task Harness_profiles_are_pinned_opaque_bytes_carried_to_resolution_without_granting_coverage()
    {
        using var f=new PackageFixture();var bytes=System.Text.Encoding.UTF8.GetBytes("{\"Complete\":true}");var path=Path.Combine(f.Root,"ordering.payload");await File.WriteAllBytesAsync(path,bytes);var sha=Convert.ToHexStringLower(SHA256.HashData(bytes));
        f.Case["harnessProfiles"]=new JsonObject{["ordering"]=new JsonObject{["role"]="harness-ordering",["schemaId"]="Json.ReplayOrderingProfile.v1",["schemaVersion"]=1,["bytes"]=bytes.Length,["sha256"]=sha,["path"]="ordering.payload"}};f.Save();
        using var accepted=await new PortableCasePackageLoader().LoadAsync(f.Root);var profile=accepted.Artifacts.Single(a=>a.SchemaId=="Json.ReplayOrderingProfile.v1");Assert.True(profile.Opaque);Assert.Equal(bytes,profile.ReadBytes());var resolved=new CasePackageResolver().Resolve(accepted);Assert.False(resolved.CoverageValidated);Assert.Equal(sha,resolved.ReadDocument()["harnessProfiles"]!["ordering"]!["sha256"]!.GetValue<string>());Assert.Contains(resolved.Origins,o=>o.Pointer.StartsWith("/harnessProfiles/",StringComparison.Ordinal));await File.WriteAllTextAsync(path,"changed");Assert.Equal(bytes,profile.ReadBytes());
    }
    sealed class PackageFixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-case-contract-"+Guid.NewGuid().ToString("N"));
        public JsonObject Case{get;}=Read("ApplicationBacktestCase.v1");public JsonObject Registry{get;}=Read("CapabilityRegistry.v1");
        readonly JsonObject raw;
        public PackageFixture()
        {
            Directory.CreateDirectory(Root);var bytes=new byte[]{1,2,3,4};File.WriteAllBytes(Path.Combine(Root,"original.payload"),bytes);raw=Descriptor("original","Binary.Exe.v1",bytes,"original.payload");
            ReplacePlaceholders(Case);var calendarBytes=new byte[]{5,6,7};File.WriteAllBytes(Path.Combine(Root,"calendar.payload"),calendarBytes);Case["time"]!["calendar"]=Descriptor("calendar","Json.CmeCalendar.v1",calendarBytes,"calendar.payload");var reference=Read("ReferenceManifest.v1");reference["enabledComponents"]=new JsonArray("MarketOutlook");
            var identityBytes=new byte[]{8,9,10};File.WriteAllBytes(Path.Combine(Root,"identity.payload"),identityBytes);reference["sourceIdentity"]!["modifications"]=Descriptor("identity","Json.W01IdentityInventory.v1",identityBytes,"identity.payload");
            var pin=Write("reference","ReferenceManifest.v1",reference);Case["reference"]=pin;
            Registry["referenceSha256"]=pin["sha256"]!.DeepClone();Registry["components"]![0]!["id"]="MarketOutlook";Registry["components"]![0]!["requiredDependencies"]=new JsonArray();Registry["components"]![0]!["optionalDependencies"]=new JsonArray();RepinRegistry();
            var baseline=Read("ConfigurationBaseline.v1");baseline["referenceSha256"]=pin["sha256"]!.DeepClone();baseline["configuration"]=reference["configuration"]!.DeepClone();Case["configurationBaseline"]=Write("configuration","ConfigurationBaseline.v1",baseline);
            foreach(var (key,schema) in new[]{("startingState","StartingState.v1"),("executionProfile","ExecutionProfile.v1"),("resourceProfile","ResourceProfile.v1"),("assertions","Assertions.v1")})
            {var doc=Read(schema);if(key=="resourceProfile")doc["metricsProfile"]=Write("metrics","MetricsProfile.v1",Read("MetricsProfile.v1"));Case[key]=Write(key,schema,doc);}
            var sources=Read("SourcesManifest.v1");ReplacePlaceholders(sources);foreach(var source in (JsonArray)sources["sources"]!)source!["format"]=source["artifact"]!["schemaId"]!.DeepClone();
            Case["sources"]=new JsonArray(Write("sources","SourcesManifest.v1",sources));Save();
        }
        public void RepinRegistry(){Case["capabilityRegistry"]=Write("registry","CapabilityRegistry.v1",Registry);Save();}
        public void Save()=>File.WriteAllBytes(Path.Combine(Root,"case.json"),CanonicalJson.Serialize(Case));
        public JsonObject ReadPinned(string key)=>(JsonObject)JsonNode.Parse(File.ReadAllBytes(Path.Combine(Root,Case[key]!["path"]!.GetValue<string>())))!;
        public void Pin(string key,string role,string schema,JsonObject value){Case[key]=Write(role,schema,value);Save();}
        JsonObject Write(string role,string schema,JsonObject doc){ReplacePlaceholders(doc);var bytes=CanonicalJson.Serialize(doc);var file=role+".payload";File.WriteAllBytes(Path.Combine(Root,file),bytes);return Descriptor(role,schema,bytes,file);}
        void ReplacePlaceholders(JsonNode? node)
        {
            if(node is JsonObject obj){foreach(var pair in obj.ToArray()){if(pair.Value is JsonObject child&&Placeholder(child))obj[pair.Key]=Replacement(child);else ReplacePlaceholders(pair.Value);}}
            else if(node is JsonArray array)for(var index=0;index<array.Count;index++){if(array[index] is JsonObject child&&Placeholder(child))array[index]=Replacement(child);else ReplacePlaceholders(array[index]);}
        }
        JsonObject Replacement(JsonObject placeholder)
        {
            var schema=placeholder["schemaId"]!.GetValue<string>();if(schema is not("MessagePack.ParameterImport.v1" or "Json.NormalFinancialRecipe.v1"))return (JsonObject)raw.DeepClone();
            var bytes=System.Text.Encoding.UTF8.GetBytes(schema);var filename=schema+".payload";File.WriteAllBytes(Path.Combine(Root,filename),bytes);return Descriptor(schema,schema,bytes,filename);
        }
        static bool Placeholder(JsonObject value)=>value.ContainsKey("schemaId")&&value.ContainsKey("role")&&value["sha256"]?.GetValue<string>()==new string('0',64);
        static JsonObject Descriptor(string role,string schema,byte[] bytes,string path)=>new(){["role"]=role,["schemaId"]=schema,["schemaVersion"]=1,["path"]=path,["bytes"]=bytes.Length,["sha256"]=Convert.ToHexStringLower(SHA256.HashData(bytes))};
        static JsonObject Read(string schema)=>(JsonObject)JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures",schema+".json")))!;
        public void Dispose()=>Directory.Delete(Root,true);
    }
}


