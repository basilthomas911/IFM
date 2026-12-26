using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
using TomasAI.IFM.Application.Backtesting.CaseBindings;

var json = new JsonSerializerOptions { WriteIndented = true };
try
{
    if(args.Length==2 && args[0]=="export-schemas")
    {
        if(Directory.Exists(args[1])||File.Exists(args[1]))throw new ArgumentException("Schema export output must be a new directory.");
        Directory.CreateDirectory(args[1]);
        foreach(var id in CaseSchemaCatalog.SchemaIds)
            await File.WriteAllTextAsync(Path.Combine(args[1],id+".schema.json"),CaseSchemaCatalog.Read(id).ToJsonString(json)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new { Status="SchemaCatalogExported", Count=CaseSchemaCatalog.SchemaIds.Count }));
        return 0;
    }
    if(args.Length<2 || args[0] is not ("resolve" or "qualify")) throw new ArgumentException("export-schemas <directory> | resolve|qualify <package-root> --content-store <directory> --output <new-directory> [--sdk-decoder <path> --sdk-sha256 <hash> --runtime-bindings <file>]");
    var options=new Dictionary<string,string>(StringComparer.Ordinal);
    for(var i=2;i<args.Length;i+=2)
    {
        if(i+1>=args.Length)throw new ArgumentException("An option value is required.");
        if(args[i] is not ("--content-store" or "--output" or "--sdk-decoder" or "--sdk-sha256" or "--runtime-bindings" or "--owner-proof-sha256") || !options.TryAdd(args[i],args[i+1]))throw new ArgumentException("Unknown or duplicate option.");
    }
    options.TryGetValue("--output",out var output);options.TryGetValue("--content-store",out var store);
    if(output is null)throw new ArgumentException("An explicit output directory is required.");
    if(args[0]=="resolve"&&options.Keys.Any(key=>key is not ("--content-store" or "--output")))throw new ArgumentException("Qualification options require the qualify command.");
    var destination=Path.GetFullPath(output);
    var input=Path.GetFullPath(args[1]);
    if(destination.Equals(input,StringComparison.OrdinalIgnoreCase) || destination.StartsWith(input+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Resolution output must be outside the immutable input package.");
    if(Directory.Exists(destination)||File.Exists(destination))throw new ArgumentException("Output must be a new directory; previous evidence is immutable.");
    using var package=await new PortableCasePackageLoader(new PackageLoadLimits(536870912,2000000000,512,32)).LoadAsync(args[1],"case.json",store);
    var resolved=new CasePackageResolver().Resolve(package);
    PortableCoverageReceipt? coverage=null;CompiledReplayEnvelope? bound=null;
    if(args[0]=="qualify")
    {
        if(!options.TryGetValue("--sdk-decoder",out var decoder)||!options.TryGetValue("--sdk-sha256",out var decoderHash))throw new ArgumentException("Qualification requires the explicit decoder path and SHA-256.");
        coverage=await new PortableSourceCoverageQualifier().QualifyAsync(package,resolved,
            new CoverageQualificationOptions(decoder,decoderHash,TimeSpan.FromMinutes(5),destination+".scratch",options.GetValueOrDefault("--owner-proof-sha256")));
        if(options.TryGetValue("--runtime-bindings",out var bindingsFile)&&coverage.CoverageValidated)
        {
            var strict=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
            var requestBytes=await File.ReadAllBytesAsync(bindingsFile);
            RejectDuplicateMembers(requestBytes);
            var request=JsonSerializer.Deserialize<RuntimeBindingRequest>(requestBytes,strict)
                ??throw new ArgumentException("A runtime binding request is required.");
            bound=new ReplayRuntimeBindingCompiler().Compile(package,resolved,coverage,request);
        }
    }
    Directory.CreateDirectory(destination);
    await File.WriteAllBytesAsync(Path.Combine(destination,"resolved-case.json"),resolved.ReadBytes());
    await File.WriteAllTextAsync(Path.Combine(destination,"field-origins.json"),JsonSerializer.Serialize(resolved.Origins,json)+"\n");
    await File.WriteAllTextAsync(Path.Combine(destination,"configuration-differences.json"),JsonSerializer.Serialize(resolved.Differences,json)+"\n");
    var receipt=new { Version=1,Status=resolved.Status,resolved.CoverageValidated,InputSha256=package.RootSha256,
        CanonicalInputSha256=package.CanonicalRootSha256,ResolvedCaseSha256=resolved.Sha256,
        Artifacts=package.Artifacts.Select(item=>new {item.Role,item.SchemaId,item.SchemaVersion,item.ContentId,item.Sha256,item.Bytes,item.Opaque}),
        TradingAuthorized=false,RuntimeBindingsGenerated=false,DevelopmentStarted=false,FullLifecyclesStarted=false };
    await File.WriteAllTextAsync(Path.Combine(destination,"schema-ready-receipt.json"),JsonSerializer.Serialize(receipt,json)+"\n");
    if(coverage is not null)
    {
        var coverageDocument=coverage.ReadDocument();
        await File.WriteAllTextAsync(Path.Combine(destination,"coverage-receipt.json"),coverageDocument.ToJsonString(json)+"\n");
        await File.WriteAllBytesAsync(Path.Combine(destination,"schema-resolved-case.json"),resolved.ReadBytes());
        await File.WriteAllTextAsync(Path.Combine(destination,"schema-field-origins.json"),JsonSerializer.Serialize(resolved.Origins,json)+"\n");
        if(coverage.CoverageValidated)
        {
            if(coverage.PackageSha256!=package.RootSha256||coverage.ResolvedSha256!=resolved.Sha256)throw new CaseContractException("COVERAGE.IDENTITY","/","Coverage receipt does not identify the accepted schema resolution.");
            var qualified=resolved.ReadDocument();qualified["resolutionStatus"]="CoverageValidated";qualified["coverageValidated"]=true;
            qualified["schemaResolvedSha256"]=resolved.Sha256;qualified["coverageReceiptSha256"]=CanonicalJson.Hash(coverageDocument);
            qualified["coverageScope"]="OfflineSourceAndOwner.v1";qualified["runtimeHostIntegrationRequired"]=true;
            qualified["assertionsExecutionValidated"]=false;qualified["orchestrationExecutionValidated"]=false;
            await File.WriteAllBytesAsync(Path.Combine(destination,"resolved-case.json"),CanonicalJson.Serialize(qualified));
            var stageOrigins=new JsonArray();
            foreach(var field in new[]{"resolutionStatus","coverageValidated","schemaResolvedSha256","coverageReceiptSha256","coverageScope","runtimeHostIntegrationRequired","assertionsExecutionValidated","orchestrationExecutionValidated"})
                stageOrigins.Add(new JsonObject{["Pointer"]="/"+field,["Origin"]="CoverageReceipt:"+CanonicalJson.Hash(coverageDocument),["ValueSha256"]=CanonicalJson.Hash(qualified[field])});
            await File.WriteAllTextAsync(Path.Combine(destination,"coverage-field-origins.json"),stageOrigins.ToJsonString(json)+"\n");
            var stagePointers=stageOrigins.Select(row=>row!["Pointer"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            var merged=new JsonArray(resolved.Origins.Where(row=>!stagePointers.Contains(row.Pointer)).Select(row=>(JsonNode)JsonSerializer.SerializeToNode(row)!).Concat(stageOrigins.Select(row=>row!.DeepClone())).OrderBy(row=>row!["Pointer"]!.GetValue<string>(),StringComparer.Ordinal).ToArray());
            await File.WriteAllTextAsync(Path.Combine(destination,"field-origins.json"),merged.ToJsonString(json)+"\n");
        }
        if(bound is not null)
        {
            await File.WriteAllBytesAsync(Path.Combine(destination,"worker-source.json"),bound.ReadDatasetBytes());
            await File.WriteAllBytesAsync(Path.Combine(destination,"worker-preset.json"),bound.ReadPresetBytes());
            await File.WriteAllBytesAsync(Path.Combine(destination,"runtime-binding-receipt.json"),bound.ReadReceiptBytes());
        }
        Console.WriteLine(JsonSerializer.Serialize(new{coverage.Status,coverage.CoverageValidated,ResolvedCaseSha256=resolved.Sha256,RuntimeBindingsGenerated=bound is not null,TradingAuthorized=false}));
        return coverage.CoverageValidated?0:3;
    }
    Console.WriteLine(JsonSerializer.Serialize(new { Status=resolved.Status,resolved.CoverageValidated,ResolvedCaseSha256=resolved.Sha256,Artifacts=package.Artifacts.Count,TradingAuthorized=false }));
    return 0;
}
catch(CaseContractException failure)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { Status="Rejected",failure.Code,failure.JsonPointer,Message=failure.Message }));
    return 2;
}
catch(Exception failure) when(failure is IOException or ArgumentException or JsonException or UnauthorizedAccessException or FormatException or InvalidOperationException or OverflowException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { Status="Rejected",Code=failure.GetType().Name,Message=failure.Message }));
    return 2;
}

static void RejectDuplicateMembers(byte[] bytes)
{
    if(bytes.Length is <1 or >1048576)throw new ArgumentException("Runtime binding request exceeds its finite byte bound.");
    var reader=new Utf8JsonReader(bytes,new JsonReaderOptions{MaxDepth=16});
    var objects=new Stack<HashSet<string>>();
    while(reader.Read())
    {
        if(reader.TokenType==JsonTokenType.StartObject)objects.Push(new(StringComparer.Ordinal));
        else if(reader.TokenType==JsonTokenType.EndObject)objects.Pop();
        else if(reader.TokenType==JsonTokenType.PropertyName&&!objects.Peek().Add(reader.GetString()!))throw new ArgumentException("Duplicate runtime binding member.");
    }
}
