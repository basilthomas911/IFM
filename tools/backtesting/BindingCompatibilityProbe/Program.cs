using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

if(args.Length==3&&args[0]=="--verify-envelope")
{
    var directory=Path.GetFullPath(args[1]);var evidence=Path.GetFullPath(args[2]);if(File.Exists(evidence))throw new ArgumentException("New evidence path required.");
    var source=await File.ReadAllBytesAsync(Path.Combine(directory,"worker-source.json"));var preset=await File.ReadAllBytesAsync(Path.Combine(directory,"worker-preset.json"));var receipt=JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(directory,"runtime-binding-receipt.json")))!.AsObject();
    var strict=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
    var normalDataset=JsonSerializer.Deserialize<ReplayEsDataset>(source,strict)??throw new Exception("Missing normal dataset.");strict=new JsonSerializerOptions(strict);strict.Converters.Add(new HarnessCaseConverter());
    var normalPreset=JsonSerializer.Deserialize<ReplayApplicationPreset>(preset,strict)??throw new Exception("Missing normal preset.");
    HarnessCaseReader.Validate(normalPreset.CaseData!);normalPreset.FinancialRecipe.Validate();normalPreset.StopRiskPolicy.Validate();
    if(FinancialCanonicalHash.Compute(normalPreset.FinancialRecipe)!=normalPreset.FinancialRecipeSha256)throw new Exception("Normal financial identity mismatch.");
    if(CanonicalJson.Hash(JsonNode.Parse(source))!=receipt["DatasetSha256"]!.GetValue<string>()||CanonicalJson.Hash(JsonNode.Parse(preset))!=receipt["PresetSha256"]!.GetValue<string>())throw new Exception("Actual wire bytes differ from compiler receipt.");
    foreach(var field in new[]{"TradingAuthorized","LaunchAuthorized","ServicesStarted","RuntimeOwnershipVerified"})if(receipt[field]!.GetValue<bool>())throw new Exception("Offline envelope claims runtime admission: "+field);
    if(!receipt["RuntimeHostIntegrationRequired"]!.GetValue<bool>())throw new Exception("Missing host integration gate.");
    var input=Path.GetFullPath(receipt["InputDirectory"]!.GetValue<string>());var locatorCount=0;
    void CheckLocators(JsonNode? node)
    {
        if(node is JsonObject obj)foreach(var pair in obj)
        {
            if(pair.Key is "Path" or "PreparedPath" or "PackageRoot")
            {var location=Path.GetFullPath(pair.Value!.GetValue<string>());if(location!=input&&!location.StartsWith(input+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("Legacy or unowned path escaped the compiled namespace.");locatorCount++;}
            else if(pair.Key=="RelativePath"&&(Path.IsPathRooted(pair.Value!.GetValue<string>())||!pair.Value.GetValue<string>().StartsWith("artifacts/",StringComparison.Ordinal)))throw new Exception("Unbound relative source locator.");
            else CheckLocators(pair.Value);
        }
        else if(node is JsonArray array)foreach(var child in array)CheckLocators(child);
    }
    CheckLocators(JsonNode.Parse(source));CheckLocators(JsonNode.Parse(preset));
    var result=new{Status="Passed",ActualEnvelopeDirectory=directory,StrictFrozenNormalDtoDeserialization=true,NormalHarnessCaseValidated=true,NormalFinancialRecipeValidated=true,NormalRiskPolicyValidated=true,NormalFinancialCanonicalHash=FinancialCanonicalHash.Compute(normalPreset.FinancialRecipe),OwnedLocatorsValidated=locatorCount,LegacyPathFallbacks=0,SourceManifestSha256=CanonicalJson.Hash(JsonNode.Parse(source)),StrategyPresetSha256=CanonicalJson.Hash(JsonNode.Parse(preset)),CoverageScope="OfflineSourceAndOwner.v1",RuntimeHostIntegrationRequired=true,InputsMaterialized=false,WorkerConstructed=false,ServicesStarted=false,TradingAuthorized=false};
    Directory.CreateDirectory(Path.GetDirectoryName(evidence)!);await File.WriteAllTextAsync(evidence,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(result));return 0;
}
if(args.Length!=3)throw new ArgumentException("<portable package root> <explicit CAS root> <new evidence output directory>");
var output=Path.GetFullPath(args[2]);if(Directory.Exists(output))throw new ArgumentException("Evidence output must be new.");Directory.CreateDirectory(output);
try
{
    using var package=await new PortableCasePackageLoader(new(MaximumTotalBytes:2_000_000_000,MaximumArtifacts:512)).LoadAsync(args[0],contentStoreRoot:args[1]);
    var resolved=new CasePackageResolver().Resolve(package);
    var request=new RuntimeBindingRequest(Guid.Parse("a1000000-0000-0000-0000-000000000002"),1,resolved.Sha256,new string('d',32),Path.Combine(output,"unprovisioned-state"),"127.0.0.1",15432,"nats://127.0.0.1:14222","qualification-postgres","qualification-nats",resolved.ReadDocument()["startingState"]!["accountRole"]!.GetValue<string>());
    var plan=new ReplayRuntimeBindingCompiler().Plan(package,resolved,request);
    var json=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
    var normalDataset=JsonSerializer.Deserialize<ReplayEsDataset>(plan.ReadDatasetBytes(),json)??throw new Exception("Normal dataset parser rejected null.");
    var settings=new JsonSerializerOptions(json);settings.Converters.Add(new HarnessCaseConverter());
    var normalPreset=JsonSerializer.Deserialize<ReplayApplicationPreset>(plan.ReadPresetBytes(),settings)??throw new Exception("Normal preset parser rejected null.");
    HarnessCaseReader.Validate(normalPreset.CaseData!);normalPreset.FinancialRecipe.Validate();normalPreset.StopRiskPolicy.Validate();
    if(FinancialCanonicalHash.Compute(normalPreset.FinancialRecipe)!=normalPreset.FinancialRecipeSha256)throw new Exception("Normal financial canonical identity differs.");
    var wrapper=package.Resolve(package.ReadCase()["workerAdapter"]!.AsObject()).ReadDocument();
    var payload=JsonNode.Parse(package.Resolve(wrapper["adapterPayload"]!.AsObject()).ReadBytes())!.AsObject();
    var badMoney=payload["Preset"]!.DeepClone().AsObject();badMoney["CommissionPerContractSideUsd"]=123;
    var negative=new List<object>();
    Reject("CostMismatch",()=>ReplayRuntimeBindingCompiler.CheckFinancial(package,resolved.ReadDocument(),badMoney,payload["Dataset"]!.AsObject()));
    var badSource=payload["Preset"]!.DeepClone().AsObject();badSource["CaseData"]!["Sources"]![0]!["ProducerVersion"]="unverified-version";
    Reject("SourceMismatch",()=>ReplayRuntimeBindingCompiler.CheckSources(package,resolved.ReadDocument(),badSource,payload["Dataset"]!.AsObject(),payload));
    var badPolicy=payload["Preset"]!.DeepClone().AsObject();badPolicy["StopRiskPolicy"]!["PerTradeRiskFraction"]=0.99;
    Reject("PolicyMismatch",()=>ReplayRuntimeBindingCompiler.CheckFinancial(package,resolved.ReadDocument(),badPolicy,payload["Dataset"]!.AsObject()));
    Reject("AccountRoleMismatch",()=>new ReplayRuntimeBindingCompiler().Plan(package,resolved,request with{AccountRole="foreign-account"}));
    var badBudget=payload["Preset"]!.DeepClone().AsObject();badBudget["PhysicalLifetime"]="23:59:00";
    Reject("ResourceBudgetMismatch",()=>ReplayRuntimeBindingCompiler.CheckFinancial(package,resolved.ReadDocument(),badBudget,payload["Dataset"]!.AsObject()));
    var badLoss=resolved.ReadDocument();badLoss["startingState"]!["lossLimit"]!["amount"]="9999";
    Reject("LossLimitMismatch",()=>ReplayRuntimeBindingCompiler.CheckFinancial(package,badLoss,payload["Preset"]!.AsObject(),payload["Dataset"]!.AsObject()));
    var badSeed=payload["Preset"]!.DeepClone().AsObject();badSeed["IndicatorSeedAsOfUtc"]="2026-11-04T14:25:01Z";
    Reject("FutureSeedSnapshot",()=>ReplayRuntimeBindingCompiler.CheckFinancial(package,resolved.ReadDocument(),badSeed,payload["Dataset"]!.AsObject()));
    var badRoute=payload["Dataset"]!.DeepClone().AsObject();badRoute["Warmup"]!["Instrument"]=9999;
    Reject("NativeRouteMismatch",()=>ReplayRuntimeBindingCompiler.CheckSources(package,resolved.ReadDocument(),payload["Preset"]!.AsObject(),badRoute,payload));
    var badParameter=payload["Preset"]!.DeepClone().AsObject();badParameter["ParameterImport"]!["Sha256"]=new string('0',64);
    Reject("ParameterPublicationMismatch",()=>ReplayRuntimeBindingCompiler.CheckSources(package,resolved.ReadDocument(),badParameter,payload["Dataset"]!.AsObject(),payload));
    if(new ReplayRuntimeBindingCompiler().Plan(package,resolved,request).DatasetSha256!=plan.DatasetSha256)throw new Exception("Binding plan is not deterministic.");
    void Reject(string name,Action action){try{action();throw new Exception("Expected rejection did not occur: "+name);}catch(CaseContractException failure){negative.Add(new {Check=name,failure.Code});}}
    await File.WriteAllBytesAsync(Path.Combine(output,"source.json"),plan.ReadDatasetBytes());await File.WriteAllBytesAsync(Path.Combine(output,"preset.json"),plan.ReadPresetBytes());await File.WriteAllBytesAsync(Path.Combine(output,"binding-plan-receipt.json"),plan.ReadReceiptBytes());
    var receipt=new{Status="Passed",NormalDatasetType=typeof(ReplayEsDataset).AssemblyQualifiedName,NormalPresetType=typeof(ReplayApplicationPreset).AssemblyQualifiedName,
        StrictNormalDtoDeserialization=true,NormalCaseValidated=true,NormalFinancialRecipeValidated=true,NormalStopPolicyValidated=true,NormalFinancialCanonicalHash=FinancialCanonicalHash.Compute(normalPreset.FinancialRecipe),
        plan.DatasetSha256,plan.PresetSha256,SourceCount=normalPreset.CaseData!.Sources.Length,NativeUniverseContracts=new[]{normalDataset.Contract}.Concat(normalDataset.CompanionFutures!.Select(row=>row.Contract)).ToArray(),NegativeChecks=negative,
        Materialized=false,WorkerConstructed=false,ServicesStarted=false,TradingAuthorized=false,CoverageValidated=false};
    await File.WriteAllTextAsync(Path.Combine(output,"normal-worker-wire-compatibility.json"),JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(receipt));return 0;
}
catch(Exception failure)
{await File.WriteAllTextAsync(Path.Combine(output,"failure.json"),JsonSerializer.Serialize(new{Status="Rejected",Code=failure is CaseContractException typed?typed.Code:failure.GetType().Name,Message=failure.Message}));Console.Error.WriteLine(failure.Message);return 2;}

