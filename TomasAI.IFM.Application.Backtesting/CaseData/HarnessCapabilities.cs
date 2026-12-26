using System.Reflection;
using System.Security.Cryptography;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

/// <summary>Capabilities are executable adapter bindings, never a Supported flag supplied by case data.</summary>
public sealed class HarnessCapabilities(HarnessRunScope scope)
{
    readonly Dictionary<string, HarnessAdapterBinding> bindings = new(StringComparer.Ordinal);

    public void Bind(HarnessAdapterBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (string.IsNullOrWhiteSpace(binding.ComponentId) || binding.Adapter is null
            || !HarnessCaseReader.Hash(binding.ImplementationSha256) || binding.ApiSignatures is null
            || binding.LogicalTimerOwners is null || binding.EffectOwners is null
            || bindings.ContainsKey(binding.ComponentId))
            throw new InvalidDataException("HARNESS.CAPABILITY.INVALID_OR_DUPLICATE");
        if (binding.ImplementationSha256 != HarnessAdapterBinding.ImplementationHash(binding.Adapter)
            || binding.ApiSignatures.Except(HarnessAdapterBinding.ImplementedSignatures(binding.Adapter), StringComparer.Ordinal).Any())
            throw new InvalidDataException("HARNESS.CAPABILITY.IMPLEMENTATION_MISMATCH");
        foreach (var effect in binding.EffectOwners)
        {
            if (effect.Key != effect.Value.Effect) throw new InvalidDataException("HARNESS.CAPABILITY.EFFECT_IDENTITY");
            effect.Value.RequireOwned(scope);
        }
        bindings.Add(binding.ComponentId, binding with { ApiSignatures = new HashSet<string>(binding.ApiSignatures, StringComparer.Ordinal),
            LogicalTimerOwners = new HashSet<string>(binding.LogicalTimerOwners, StringComparer.Ordinal),
            EffectOwners = new Dictionary<string, IHarnessEffectOwner>(binding.EffectOwners, StringComparer.Ordinal) });
    }

    public HarnessCapabilityResolution Resolve(HarnessCase value)
        => ResolveCore(value, ["reference:independent host capability profile required"]);

    public HarnessCapabilityResolution Resolve(HarnessCase value, HarnessCapabilityProfile profile)
    {
        HarnessCaseReader.Validate(value);
        return ResolveCore(profile.Require(value), []);
    }

    HarnessCapabilityResolution ResolveCore(HarnessCase value, string[] preflightFailures)
    {
        HarnessCaseReader.Validate(value);
        var failures = new List<string>(preflightFailures); var accepted = new List<string>();
        var components = value.Components.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var id in HarnessCaseReader.Closure(value))
        {
            var required = components[id];
            if (!bindings.TryGetValue(id, out var binding)) { failures.Add(id + ":unbound adapter"); continue; }
            var issues = new List<string>();
            foreach (var api in required.RequiredApiSignatures)
                if (!binding.ApiSignatures.Contains(api)) issues.Add("unbound API " + api);
            foreach (var timer in required.LogicalTimerOwners)
                if (!binding.LogicalTimerOwners.Contains(timer)) issues.Add("unbound timer " + timer);
            foreach (var effect in required.ExternalEffects)
                if (!binding.EffectOwners.TryGetValue(effect, out var owner)) issues.Add("unowned effect " + effect);
                else owner.RequireOwned(scope);
            if (issues.Count != 0) failures.AddRange(issues.Select(issue => id + ":" + issue));
            else accepted.Add(id);
        }
        return new(accepted.ToArray(), failures.ToArray());
    }
}

/// <summary>Created by the host from an actual adapter instance and its compiled implementation identity.</summary>
public sealed record HarnessAdapterBinding(string ComponentId, object Adapter, string ImplementationSha256,
    IReadOnlySet<string> ApiSignatures, IReadOnlySet<string> LogicalTimerOwners,
    IReadOnlyDictionary<string, IHarnessEffectOwner> EffectOwners)
{
    public static string ImplementationHash(object adapter)
        => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(adapter.GetType().Assembly.Location)));

    public static IReadOnlySet<string> ImplementedSignatures(object adapter)
        => adapter.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsAbstract).Select(Signature).ToHashSet(StringComparer.Ordinal);

    public static string Signature(MethodInfo method) => $"{TypeName(method.ReturnType)} {method.Name}({string.Join(",", method.GetParameters().Select(p => TypeName(p.ParameterType)))})";

    static string TypeName(Type type) => type.IsByRef ? TypeName(type.GetElementType()!) + "&"
        : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
        : type.IsGenericType ? type.GetGenericTypeDefinition().FullName!.Split('`')[0] + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">"
        : type.FullName ?? type.Name;
}

public sealed record HarnessCapabilityResolution(string[] BoundComponents, string[] Failures)
{
    public bool Complete => Failures.Length == 0;
    public void RequireComplete()
    {
        if (!Complete) throw new InvalidDataException("HARNESS.CAPABILITY.INCOMPLETE:" + string.Join(";", Failures));
    }
}

public interface IHarnessEffectOwner
{
    string Effect { get; }
    void RequireOwned(HarnessRunScope scope);
}

/// <summary>An effect authorization is tied to one run, generation and mutable root.</summary>
public sealed record HarnessRunScope(Guid RunId, long Generation, string MutableRoot)
{
    public string ResolveMutableFile(string relativePath)
    {
        if (RunId == Guid.Empty || Generation <= 0 || !Path.IsPathFullyQualified(MutableRoot)
            || !HarnessCaseReader.LocalPath(relativePath.Replace('\\', '/')))
            throw new InvalidDataException("HARNESS.EFFECT.INVALID_SCOPE");
        var root = Path.GetFullPath(MutableRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("HARNESS.EFFECT.ESCAPES_RUN");
        for (var current = new FileInfo(path).Directory; current is not null; current = current.Parent)
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("HARNESS.EFFECT.LINK_FORBIDDEN");
        var file = new FileInfo(path);
        if (file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("HARNESS.EFFECT.LINK_FORBIDDEN");
        return path;
    }
}

/// <summary>Checks the owning scope before a permitted effect; production destinations cannot be delegated implicitly.</summary>
public sealed class HarnessEffectLease(string effect, HarnessRunScope owner) : IHarnessEffectOwner
{
    public string Effect { get; } = string.IsNullOrWhiteSpace(effect) ? throw new ArgumentException("Effect required.", nameof(effect)) : effect;
    public void RequireOwned(HarnessRunScope scope)
    {
        if (scope != owner || owner.RunId == Guid.Empty || owner.Generation <= 0 || !Path.IsPathFullyQualified(owner.MutableRoot))
            throw new InvalidOperationException("HARNESS.EFFECT.OWNER_FENCED");
    }
}
