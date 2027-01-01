using System.Text.Json.Nodes;

namespace TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed record FieldOrigin(string Pointer,string Origin,string ValueSha256);
public sealed record ResolutionDifference(string Pointer,string PriorSha256,string ValueSha256,string Origin,string Reason);
public sealed class ResolvedCasePackage
{
    readonly byte[] bytes;readonly FieldOrigin[] origins;readonly ResolutionDifference[] differences;
    public string Status=>"SchemaReady";public bool CoverageValidated=>false;public string Sha256{get;}
    internal ResolvedCasePackage(JsonObject value,IEnumerable<FieldOrigin> origins,IEnumerable<ResolutionDifference> differences)
    {bytes=CanonicalJson.Serialize(value);Sha256=CanonicalJson.Hash(value);this.origins=origins.OrderBy(row=>row.Pointer,StringComparer.Ordinal).ToArray();this.differences=differences.OrderBy(row=>row.Pointer,StringComparer.Ordinal).ThenBy(row=>row.Origin,StringComparer.Ordinal).ToArray();}
    public byte[] ReadBytes()=>bytes.ToArray();public JsonObject ReadDocument()=>(JsonObject)JsonNode.Parse(bytes)!;
    public IReadOnlyList<FieldOrigin> Origins=>Array.AsReadOnly(origins);public IReadOnlyList<ResolutionDifference> Differences=>Array.AsReadOnly(differences);
}

public sealed class CasePackageResolver
{
    public ResolvedCasePackage Resolve(AcceptedCasePackage package)
    {
        var input=package.ReadCase();var referenceDescriptor=Object(input["reference"]);var baselineDescriptor=Object(input["configurationBaseline"]);
        var reference=package.Resolve(referenceDescriptor).ReadDocument();var baseline=package.Resolve(baselineDescriptor).ReadDocument();
        if(baseline["referenceSha256"]?.GetValue<string>()!=referenceDescriptor["sha256"]?.GetValue<string>())Fail("PKG.BASELINE_REFERENCE","/configurationBaseline","Configuration is not pinned to the selected reference.");
        var enabled=(reference["enabledComponents"] as JsonArray??throw new CaseContractException("PKG.REFERENCE","/reference","Enabled reference components are required.")).Select(row=>row!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        foreach(var feature in (JsonArray)input["featuresUnderTest"]!["features"]!)if(feature!["enabled"]!.GetValue<bool>()&&!enabled.Contains(feature["id"]!.GetValue<string>()))Fail("PKG.FEATURE","/featuresUnderTest","Feature is not enabled in the selected reference.");
        var registry=package.Resolve(Object(input["capabilityRegistry"])).ReadDocument();
        if(registry["referenceSha256"]?.GetValue<string>()!=referenceDescriptor["sha256"]?.GetValue<string>())Fail("PKG.REGISTRY_REFERENCE","/capabilityRegistry","Registry is not pinned to the selected reference.");
        CheckComponents(registry,enabled);
        var effective=new JsonObject{["schemaVersion"]=1,["caseId"]=input["caseId"]!.DeepClone(),["casePurpose"]=input["casePurpose"]!.DeepClone(),
            ["resolutionStatus"]="SchemaReady",["coverageValidated"]=false,["referenceSha256"]=referenceDescriptor["sha256"]!.DeepClone(),
            ["capabilityRegistrySha256"]=Object(input["capabilityRegistry"])["sha256"]!.DeepClone(),["configurationVariant"]=baseline["variantId"]!.DeepClone(),
            ["configuration"]=reference["configuration"]!.DeepClone(),["time"]=input["time"]!.DeepClone(),["featuresUnderTest"]=input["featuresUnderTest"]!.DeepClone(),
            ["evidenceKind"]=input["evidenceKind"]!.DeepClone(),["provenance"]=input["provenance"]!.DeepClone()};
        var origins=new Dictionary<string,FieldOrigin>(StringComparer.Ordinal);var differences=new List<ResolutionDifference>();
        void Stamp(JsonNode? value,string pointer,string origin){foreach(var row in Leaves(value,pointer))origins[row.Pointer]=new(row.Pointer,origin,CanonicalJson.Hash(row.Value));}
        Stamp(effective,"","Case:"+package.CanonicalRootSha256);Stamp(effective["configuration"],"/configuration","Reference:"+referenceDescriptor["sha256"]!.GetValue<string>());
        if(input["harnessProfiles"] is JsonObject harnessProfiles)
        {
            foreach(var (_,node) in harnessProfiles){var descriptor=Object(node);var artifact=package.Resolve(descriptor);if(!artifact.Opaque)Fail("PKG.HARNESS_PROFILE_CODEC","/harnessProfiles","Harness policy bytes require their explicit opaque owner codec.");}
            effective["harnessProfiles"]=harnessProfiles.DeepClone();Stamp(effective["harnessProfiles"],"/harnessProfiles","PinnedHarnessProfiles:"+CanonicalJson.Hash(harnessProfiles));
        }
        var oldConfig=effective["configuration"]!.DeepClone();var config=baseline["configuration"]!.DeepClone();
        foreach(var selector in ((JsonObject)oldConfig).Where(pair=>pair.Key!="parameterPublications"))
            if(CanonicalJson.Hash(selector.Value)!=CanonicalJson.Hash(config[selector.Key]))
                Fail("PKG.ACTIVATION_VARIANT","/configuration/"+selector.Key,"A portable configuration variant cannot change reference consumer activation or policy selectors.");
        if(CanonicalJson.Hash(oldConfig)!=CanonicalJson.Hash(config)&&string.IsNullOrWhiteSpace(baseline["policyDifferenceReason"]?.GetValue<string>()))
            Fail("PKG.POLICY_VARIANT","/configurationBaseline","A reference-derived policy difference requires a named reason.");
        effective["configuration"]=config;foreach(var key in origins.Keys.Where(key=>key.StartsWith("/configuration/",StringComparison.Ordinal)).ToArray())origins.Remove(key);
        Stamp(config,"/configuration","Configuration:"+baselineDescriptor["sha256"]!.GetValue<string>());
        Diff(oldConfig,config,"/configuration","Configuration",baseline["policyDifferenceReason"]?.GetValue<string>()??"Pinned identical configuration",differences);
        var sectionSchemas=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var key in new[]{"startingState","executionProfile","resourceProfile","assertions","orchestrationProfile","reusablePreparation","workerAdapter"})
        {
            if(input[key] is null)continue;
            if(input[key] is JsonArray list)
            {
                var values=new JsonArray();foreach(var item in list){var descriptor=Object(item);values.Add(package.Resolve(descriptor).ReadDocument());}
                effective[key]=values;Stamp(values,"/"+key,"Pinned:"+CanonicalJson.Hash(input[key]));
            }
            else
            {
                var descriptor=Object(input[key]);effective[key]=package.Resolve(descriptor).ReadDocument();sectionSchemas[key]=descriptor["schemaId"]!.GetValue<string>();
                Stamp(effective[key],"/"+key,"Pinned:"+descriptor["sha256"]!.GetValue<string>());
            }
        }
        var sources=new JsonArray();foreach(var descriptor in (JsonArray)input["sources"]!)sources.Add(package.Resolve(Object(descriptor)).ReadDocument());
        effective["sources"]=sources;Stamp(sources,"/sources","Pinned:"+CanonicalJson.Hash(input["sources"]));
        var targets=new HashSet<string>(StringComparer.Ordinal);
        foreach(var operation in input["overrides"] as JsonArray??new())
        {
            var item=Object(operation);var target=item["target"]!.GetValue<string>();var category=item["category"]!.GetValue<string>();
            var allowed=category switch{"SourceDataset"=>"/sources","TimeInterval"=>"/time","StartingFinancialValues"=>"/startingState",
                "ExecutionModel"=>"/executionProfile","ResourceLimits"=>"/resourceProfile","Assertions"=>"/assertions","ParameterPublication"=>"/configuration/parameterPublications",_=>null};
            if(allowed is null||target!=allowed&&!target.StartsWith(allowed+"/",StringComparison.Ordinal))Fail("PKG.OVERRIDE_CATEGORY",target,"Override category cannot change this target.");
            if(targets.Any(existing=>target==existing||target.StartsWith(existing+"/",StringComparison.Ordinal)||existing.StartsWith(target+"/",StringComparison.Ordinal)))Fail("PKG.OVERRIDE_CONFLICT",target,"Duplicate/overlapping overrides are forbidden.");
            targets.Add(target);var (parent,key)=Target(effective,target);var prior=parent[key];
            var preserveDescriptors=target is not ("/sources" or "/startingState" or "/executionProfile" or "/resourceProfile" or "/assertions");
            if(item.ContainsKey("expectedValue")==item.ContainsKey("expectedSha256"))Fail("PKG.OVERRIDE_PRIOR",target,"Exactly one prior value or canonical hash is required.");
            var expected=item["expectedSha256"]?.GetValue<string>()??CanonicalJson.Hash(Unwrap(package,Object(item["expectedValue"]),preserveDescriptors));
            if(CanonicalJson.Hash(prior)!=expected)Fail("PKG.OVERRIDE_OLD_MISMATCH",target,"Prior value/hash no longer matches accepted data.");
            var replacement=Unwrap(package,Object(item["value"]),preserveDescriptors);var reason=item["reason"]!.GetValue<string>();
            parent[key]=replacement;foreach(var pointer in origins.Keys.Where(value=>value==target||value.StartsWith(target+"/",StringComparison.Ordinal)).ToArray())origins.Remove(pointer);
            Stamp(replacement,target,"Override:"+category);Diff(prior,replacement,target,"Override:"+category,reason,differences);
        }
        // Revalidate complete replaced documents; leaf operations cannot evade their enclosing typed schema.
        foreach(var section in sectionSchemas)CaseContractValidator.Validate(Object(effective[section.Key]),section.Value);
        var configurationForValidation=(JsonObject)baseline.DeepClone();configurationForValidation["configuration"]=effective["configuration"]!.DeepClone();CaseContractValidator.Validate(configurationForValidation,"ConfigurationBaseline.v1");
        var rootForValidation=(JsonObject)input.DeepClone();rootForValidation["time"]=effective["time"]!.DeepClone();CaseContractValidator.Validate(rootForValidation,"ApplicationBacktestCase.v1");
        foreach(var source in (JsonArray)effective["sources"]!)CaseContractValidator.Validate(Object(source),"SourcesManifest.v1");
        var sourceIds=new HashSet<string>(StringComparer.Ordinal);
        foreach(var manifest in (JsonArray)effective["sources"]!)foreach(var source in (JsonArray)manifest!["sources"]!)
        {
            if(!sourceIds.Add(source!["id"]!.GetValue<string>()))Fail("PKG.SOURCE_IDENTITY","/sources","Source identities must be unique across all manifests.");
            if(source["format"]!.GetValue<string>()!=source["artifact"]!["schemaId"]!.GetValue<string>())Fail("PKG.SOURCE_FORMAT","/sources","Source format must identify its exact registered artifact codec.");
        }
        foreach(var assertion in (JsonArray)effective["assertions"]!["assertions"]!)
            if(assertion!["caseId"]!.GetValue<string>()!=input["caseId"]!.GetValue<string>())Fail("PKG.ASSERTION_CASE","/assertions","Assertion belongs to a different case.");
        var assertionIds=((JsonArray)effective["assertions"]!["assertions"]!).Select(row=>row!["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        if(input["casePurpose"]!.GetValue<string>()=="HappyLifecycle")
        {
            var contracts=((JsonArray)effective["sources"]!).SelectMany(manifest=>((JsonArray)manifest!["sources"]!).SelectMany(source=>((JsonArray)source!["contracts"]!).Select(value=>value!.GetValue<string>()))).ToHashSet(StringComparer.Ordinal);
            foreach(var assertion in (JsonArray)effective["assertions"]!["assertions"]!)
            {
                var financial=assertion!["expected"]?["financialRole"] is not null;
                if(!financial)continue;
                if(assertion["scope"]!["accountRole"]!.GetValue<string>()!=effective["startingState"]!["accountRole"]!.GetValue<string>()||
                    assertion["scope"]!["strategy"]!.GetValue<string>()!=effective["assertions"]!["targetStrategy"]!.GetValue<string>()||
                    !contracts.Contains(assertion["scope"]!["contract"]!.GetValue<string>()))
                    Fail("PKG.FINANCIAL_ASSERTION_SCOPE","/assertions","Happy lifecycle financial assertions must address the declared account, strategy and source contract.");
            }
        }
        if(effective["orchestrationProfile"] is JsonObject orchestration)
            foreach(var action in (JsonArray)orchestration["actions"]!)
            {
                foreach(var id in (JsonArray)action!["assertionIds"]!)
                    if(!assertionIds.Contains(id!.GetValue<string>()))Fail("PKG.ORCHESTRATION_ASSERTION","/orchestrationProfile","Action references an unknown assertion.");
                if(action["trigger"]!["kind"]!.GetValue<string>()=="SourceOrdinal")
                {
                    var role=action["trigger"]!["sourceRole"]!.GetValue<string>();
                    if(!((JsonArray)effective["sources"]!).Any(manifest=>((JsonArray)manifest!["sources"]!).Any(source=>source!["role"]!.GetValue<string>()==role)))
                        Fail("PKG.ORCHESTRATION_SOURCE","/orchestrationProfile","Source ordinal trigger references an unknown input source role.");
                }
            }
        // Classification follows all accepted material documents, never a case label or eventual observed result.
        if(input["evidenceKind"]!.GetValue<string>()=="Recorded"&&(ContainsControlled(effective)||package.Artifacts.Where(row=>!row.Opaque).Any(row=>ContainsControlled(row.ReadDocument()))))
            Fail("PKG.EVIDENCE_CLASS","/evidenceKind","Controlled/transformed inputs cannot be classified Recorded.");
        effective["inputPins"]=new JsonArray(package.Artifacts.Select(row=>(JsonNode)new JsonObject{["schemaId"]=row.SchemaId,["schemaVersion"]=row.SchemaVersion,["sha256"]=row.Sha256,["bytes"]=row.Bytes}).ToArray());
        Stamp(effective["inputPins"],"/inputPins","AcceptedContentGraph");
        return new(effective,origins.Values,differences);
    }
    static bool ContainsControlled(JsonNode? value)
    {
        if(value is JsonObject obj){if(obj["evidenceKind"]?.GetValue<string>()=="SyntheticControlled"||obj["classification"]?.GetValue<string>()=="SyntheticControlled")return true;return obj.Any(pair=>ContainsControlled(pair.Value));}
        return value is JsonArray array&&array.Any(ContainsControlled);
    }
    static JsonNode? Unwrap(AcceptedCasePackage package,JsonObject operand,bool preserveDescriptor=false)
    {
        if(operand["type"]!.GetValue<string>()=="Descriptor")return preserveDescriptor?operand["value"]!.DeepClone():package.Resolve(Object(operand["value"])).ReadDocument();
        if(operand["type"]!.GetValue<string>()=="Array")return new JsonArray(((JsonArray)operand["value"]!).Select(value=>Unwrap(package,Object(value),preserveDescriptor)).ToArray());
        return operand["value"]?.DeepClone();
    }
    static (JsonObject Parent,string Key) Target(JsonObject document,string pointer)
    {
        if(!pointer.StartsWith('/')||pointer.Contains("//",StringComparison.Ordinal))throw new CaseContractException("PKG.OVERRIDE_TARGET",pointer,"A canonical JSON pointer is required.");
        var parts=pointer[1..].Split('/').Select(Unescape).ToArray();JsonNode current=document;
        for(var index=0;index<parts.Length-1;index++)
        {
            if(current is not JsonObject obj||!obj.TryGetPropertyValue(parts[index],out var next)||next is null)Fail("PKG.OVERRIDE_TARGET",pointer,"Unknown target or partial array modification.");
            current=((JsonObject)current)[parts[index]]!;
        }
        if(current is not JsonObject parent||!parent.ContainsKey(parts[^1]))throw new CaseContractException("PKG.OVERRIDE_TARGET",pointer,"Unknown target or partial array modification.");
        return(parent,parts[^1]);
    }
    static string Unescape(string value)
    {for(var i=0;i<value.Length;i++)if(value[i]=='~'&&(i+1==value.Length||value[++i] is not('0' or '1')))Fail("PKG.OVERRIDE_TARGET","/","Invalid JSON pointer escape.");return value.Replace("~1","/",StringComparison.Ordinal).Replace("~0","~",StringComparison.Ordinal);}
    static JsonObject Object(JsonNode? node)=>node as JsonObject??throw new CaseContractException("PKG.OBJECT","/","A typed object is required.");
    static IEnumerable<(string Pointer,JsonNode? Value)> Leaves(JsonNode? value,string pointer)
    {
        if(value is JsonObject obj&&obj.Count>0){foreach(var pair in obj)foreach(var leaf in Leaves(pair.Value,pointer+"/"+pair.Key.Replace("~","~0",StringComparison.Ordinal).Replace("/","~1",StringComparison.Ordinal)))yield return leaf;}
        else if(value is JsonArray array&&array.Count>0){for(var index=0;index<array.Count;index++)foreach(var leaf in Leaves(array[index],pointer+"/"+index))yield return leaf;}
        else yield return(pointer,value);
    }
    static void Diff(JsonNode? old,JsonNode? value,string pointer,string origin,string reason,List<ResolutionDifference> results)
    {
        if(CanonicalJson.Hash(old)==CanonicalJson.Hash(value))return;
        if(old is JsonObject first&&value is JsonObject second)
        {foreach(var key in first.Select(pair=>pair.Key).Union(second.Select(pair=>pair.Key)).Order(StringComparer.Ordinal))Diff(first[key],second[key],pointer+"/"+key.Replace("~","~0",StringComparison.Ordinal).Replace("/","~1",StringComparison.Ordinal),origin,reason,results);}
        else results.Add(new(pointer,CanonicalJson.Hash(old),CanonicalJson.Hash(value),origin,reason));
    }
    static void CheckComponents(JsonObject registry,HashSet<string> enabled)
    {
        var items=(registry["components"] as JsonArray??new()).Select(Object).ToDictionary(item=>item["id"]!.GetValue<string>(),StringComparer.Ordinal);
        var active=new HashSet<string>(StringComparer.Ordinal);var done=new HashSet<string>(StringComparer.Ordinal);
        void Visit(string id)
        {
            if(!items.TryGetValue(id,out var item))Fail("PKG.COMPONENT_UNRESOLVED","/capabilityRegistry",id);
            if(done.Contains(id))return;if(!active.Add(id))Fail("PKG.COMPONENT_CYCLE","/capabilityRegistry",string.Join(" -> ",active)+" -> "+id);
            foreach(var dependency in item!["requiredDependencies"] as JsonArray??new())Visit(dependency!.GetValue<string>());
            // Optional condition evaluation belongs to W02b; identities and cycles are still syntax checked.
            foreach(var dependency in item["optionalDependencies"] as JsonArray??new())Visit(dependency!["id"]!.GetValue<string>());
            active.Remove(id);done.Add(id);
        }
        foreach(var id in enabled.Concat(items.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))Visit(id);
    }
    static void Fail(string code,string pointer,string message)=>throw new CaseContractException(code,pointer,message);
}
