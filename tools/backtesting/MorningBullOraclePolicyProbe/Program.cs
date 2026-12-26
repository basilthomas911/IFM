using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;

var frozen = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) => File.Exists(Path.Combine(frozen, name.Name + ".dll"))
    ? AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(frozen, name.Name + ".dll")) : null;
Probe.Run(frozen, Path.GetFullPath(args[1]), args[2], Path.GetFullPath(args[3]));

static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Run(string frozen, string input, string expectedSha256, string output)
    {
        if (File.Exists(output)) throw new IOException("New immutable proof output required.");
        var parameters = CompositionDefaultProfiles.Parameters(TimeFrameType.Daily);
        if (parameters.MidpointToNaturalFraction != .50m || parameters.MaximumAdverseMoveTicks != 0)
            throw new InvalidDataException("Pinned normal reference pricing differs; oracle must be derived again.");
        var bytes = File.ReadAllBytes(input);
        var archive = new ReplayParameterImportArchive(bytes, expectedSha256);
        var plan = archive.Read();
        var components = plan.Steps.Select(step => step.Version.Reference.ComponentCode).Distinct().Order().ToArray();
        if (components.Length != 1 || components[0] != "strategy-workflow.regime-discovery")
            throw new InvalidDataException("Parameter archive changes another policy; full typed composition binding required.");
        object Pin(string name)
        {
            var path = Path.Combine(frozen, name + ".dll");
            return new { Path = path, Bytes = new FileInfo(path).Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) };
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new {
            Version = 1, Scope = "Frozen normal pricing defaults and original typed parameter reader; no host, service, actor, broker or strategy execution",
            MidpointToNaturalFraction = parameters.MidpointToNaturalFraction.ToString(System.Globalization.CultureInfo.InvariantCulture),
            MaximumAdverseMoveTicks = parameters.MaximumAdverseMoveTicks, TypedParameterImportSha256 = archive.Sha256,
            TypedSteps = plan.Steps.Length, TypedComponentCodes = components, ParameterImportOverridesComposition = false,
            PricePolicyRuntimeReadbackQualified = false,
            Meaning = "Pins the exact normal reference/default recipe and proves this import is not a composition override. Later actual normal publication/assignment readback must agree; no caller-authored policy is injected.",
            FrozenAssemblies = new[] { Pin("TomasAI.IFM.Domain.Trade"), Pin("TomasAI.IFM.Application.Contracts.Trade"), Pin("TomasAI.IFM.Application.Backtesting.RunHost") },
            ApplicationStarted = false, OrdersCreated = false, FullLifecycleQualified = false
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Frozen normal pricing .50/0 and original four-step Regime-only import verified; no application started.");
    }
}
