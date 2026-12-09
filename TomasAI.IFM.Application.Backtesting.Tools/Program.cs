using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Contracts;

if (args.Length == 6 && args[0] == "verify-successor-reset-with-historical-startup")
{
    Environment.ExitCode = await SuccessorResetProbe.RunAsync(args[1], args[2], args[3], args[4], verifyActors: true, historyManifest: args[5]);
    return;
}
if (args.Length == 6 && args[0] == "verify-run-historical-startup")
{
    Environment.ExitCode = await RunActorBootstrapProbe.RunAsync(args[1], args[2], args[3], args[4], args[5]);
    return;
}

if (args.Length == 5 && args[0] == "verify-successor-reset-with-actor-bootstrap")
{
    Environment.ExitCode = await SuccessorResetProbe.RunAsync(args[1], args[2], args[3], args[4], verifyActors: true);
    return;
}

if (args.Length == 5 && args[0] == "verify-run-actor-bootstrap")
{
    Environment.ExitCode = await RunActorBootstrapProbe.RunAsync(args[1], args[2], args[3], args[4]);
    return;
}

if (args.Length == 3 && args[0] == "verify-calendar-archive")
{
    Environment.ExitCode = await CalendarArchiveProbe.RunAsync(args[1], args[2]);
    return;
}

if (args.Length == 5 && args[0] == "verify-replay-session-reference")
{
    Environment.ExitCode = await ReplayReferencePreparationProbe.RunAsync(args[1], args[2], args[3], args[4]);
    return;
}
if (args.Length == 5 && args[0] == "verify-replay-session-reference-and-market")
{
    Environment.ExitCode = await ReplayReferencePreparationProbe.RunAsync(args[1], args[2], args[3], args[4], verifyMarket: true);
    return;
}

if (args.Length == 4 && args[0] == "verify-successor-reset")
{
    Environment.ExitCode = await SuccessorResetProbe.RunAsync(args[1], args[2], args[3]);
    return;
}
if (args.Length == 5 && args[0] == "verify-successor-reset-with-reference")
{
    Environment.ExitCode = await SuccessorResetProbe.RunAsync(args[1], args[2], args[3], args[4]);
    return;
}
if (args.Length == 5 && args[0] == "verify-successor-reset-with-market")
{
    Environment.ExitCode = await SuccessorResetProbe.RunAsync(args[1], args[2], args[3], args[4], verifyMarket: true);
    return;
}

if (args.Length == 4 && args[0] == "verify-es-replay-owner")
{
    Environment.ExitCode = await EsMarketDataOwnerProbe.RunAsync(args[1], args[2], args[3]);
    return;
}

if (args.Length == 3 && args[0] == "verify-replay-initial-history")
{
    Environment.ExitCode = await InitialHistoryProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-replay-warmup")
{
    Environment.ExitCode = await WarmupPreparationProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-replay-definitions")
{
    Environment.ExitCode = await DefinitionPreparationProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-replay-archive")
{
    Environment.ExitCode = await ArchiveReplayProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-host-storage")
{
    Environment.ExitCode = await HostStorageProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-control-storage")
{
    Environment.ExitCode = await ControlStorageProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-host-messaging")
{
    Environment.ExitCode = await MessagingProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-control-runtime")
{
    Environment.ExitCode = await ControlRuntimeProbe.RunAsync(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "verify-generation-resources")
{
    Environment.ExitCode = await ControlRuntimeProbe.RunAsync(args[1], args[2], exerciseGenerationResources: true);
    return;
}
if (args.Length == 4 && args[0] == "resume-generation-qualification")
{
    Environment.ExitCode = await ControlRuntimeProbe.RunAsync(args[1], args[2], exerciseGenerationResources: true, resumeQualification: Guid.Parse(args[3]));
    return;
}

if (args.Length != 2 || args[0] != "inventory-market-data")
    throw new ArgumentException("Usage: inventory-market-data <output-json>; no runtime services are started.");
var api = typeof(IMarketDataApi);
static string TypeName(Type type) => type.IsGenericType
    ? type.GetGenericTypeDefinition().FullName!.Split('`')[0] + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">"
    : type.FullName ?? type.Name;
var methods = api.GetMethods().Where(method => !method.IsSpecialName)
    .OrderBy(method => method.Name, StringComparer.Ordinal).ThenBy(method => method.ToString(), StringComparer.Ordinal)
    .Select(method => new
    {
        Kind = "Method", method.Name, ReturnType = TypeName(method.ReturnType),
        Signature = method.Name + "(" + string.Join(",", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType))) + ")",
        Parameters = method.GetParameters().Select(parameter => new { parameter.Name, Type = TypeName(parameter.ParameterType), parameter.IsOptional }),
        HasDefaultBody = !method.IsAbstract, HostOwned = method.IsDefined(typeof(MarketDataHostOperationAttribute)),
        ReplayDisposition = "PendingBehaviorAndReachabilityQualification"
    }).ToArray();
var properties = api.GetProperties().OrderBy(property => property.Name, StringComparer.Ordinal)
    .Select(property => new { Kind = "Property", property.Name, Type = TypeName(property.PropertyType),
        HasDefaultBody = property.GetMethod is { IsAbstract: false }, ReplayDisposition = "PendingBehaviorAndReachabilityQualification" }).ToArray();
var report = new
{
    Contract = api.FullName, api.Module.ModuleVersionId,
    AssemblySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(api.Assembly.Location))),
    MethodCount = methods.Length, PropertyCount = properties.Length,
    Members = methods, Properties = properties, RuntimeServicesStarted = false, CompleteCapabilityQualification = false
};
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
Console.WriteLine($"Inventoried {methods.Length} methods and {properties.Length} properties; per-member behavior qualification remains pending. Output: {output}");
