using System.Reflection;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Api.Nats.Client;

/// <summary>Exports the compiled wire schema independently of optional desktop fixtures.</summary>
internal static class ContractSchemaFixtures
{
    public static int Export(string output)
    {
        // Reflect actual compiled client contracts rather than inferring MessagePack keys from names.
        var visited = new HashSet<string>();
        var assemblies = new Queue<Assembly>();
        assemblies.Enqueue(typeof(MarketDataQueryApi).Assembly);
        var types = new List<Type>();
        while (assemblies.TryDequeue(out var assembly))
        {
            if (!visited.Add(assembly.FullName!)) continue;
            types.AddRange(assembly.GetExportedTypes());
            foreach (var reference in assembly.GetReferencedAssemblies().Where(a => a.Name!.StartsWith("TomasAI.IFM.", StringComparison.Ordinal)))
                assemblies.Enqueue(Assembly.Load(reference));
        }
        // Framework enums used by typed domain fields are wire contracts too.
        types.AddRange([typeof(DayOfWeek),typeof(DateTimeKind)]);
        var namedModels=types.Where(t=>t.Namespace=="TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels").ToHashSet();
        bool Named(Type type)=>type.GetCustomAttribute<MessagePackObjectAttribute>()?.KeyAsPropertyName==true||namedModels.Contains(type)&&type.GetCustomAttribute<MessagePackObjectAttribute>() is null;
        var schemas = types.Distinct().Where(t => t.GetCustomAttribute<MessagePackObjectAttribute>() != null || t.IsEnum || t.GetCustomAttributes<UnionAttribute>().Any() || namedModels.Contains(t))
            .OrderBy(t => t.FullName).Select(t => new {
                type = t.FullName, isEnum = t.IsEnum,
                errorId = t.GetField("ErrorId", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetRawConstantValue(),
                mapByName = Named(t),
                genericParameters = t.IsGenericTypeDefinition ? t.GetGenericArguments().Select(a=>a.Name).ToArray() : [],
                unions = t.GetCustomAttributes<UnionAttribute>().Select(u=>new{tag=u.Key,type=u.SubType.ToString()}).ToArray(),
                enumValues = t.IsEnum ? Enum.GetNames(t).Select(n => new { name = n, value = Convert.ToInt64(Enum.Parse(t, n)) }).ToArray() : null,
                members = t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .Select(m => new { member = m, key = m.GetCustomAttribute<KeyAttribute>() })
                    .Where(m => m.member.GetCustomAttribute<IgnoreMemberAttribute>() == null && (m.key != null ||
                        Named(t) &&
                        (m.member is PropertyInfo {GetMethod.IsPublic:true} p && p.GetIndexParameters().Length==0 || m.member is FieldInfo {IsPublic:true})))
                    .Select(m => new {
                        name = m.member.Name, index = Named(t) ? null : m.key?.IntKey,
                        mapKey = Named(t) ? m.member.Name : m.key?.StringKey,
                        type = (m.member is PropertyInfo p ? p.PropertyType : ((FieldInfo)m.member).FieldType).ToString()
                    }).ToArray(),
                actor = t.GetField("Actor", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetRawConstantValue(),
                verb = t.GetField("Verb", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetRawConstantValue()
            }).ToArray();
        FixtureFiles.WriteAllText(Path.Combine(output, "contracts.json"), JsonSerializer.Serialize(schemas, new JsonSerializerOptions { WriteIndented = true }));
        return schemas.Length;
    }
}
