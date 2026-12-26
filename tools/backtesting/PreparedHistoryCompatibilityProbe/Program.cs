using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if(args.Length==5&&args[0]=="--identity"){if(File.Exists(args[4]))throw new IOException("Receipt exists");Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[4]))!);File.WriteAllText(args[4],JsonSerializer.Serialize(PreparedIdentityInspection.Inspect(args[1],args[2],args[3]),new JsonSerializerOptions{WriteIndented=true}));return;}
if (args.Length != 3 || File.Exists(args[2])) throw new ArgumentException("<old immutable directory> <new labelled directory> <new receipt>");
var opcodes = typeof(OpCodes).GetFields(BindingFlags.Static | BindingFlags.Public).Where(f => f.FieldType == typeof(OpCode))
    .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
var unresolved = new List<string>();
string Member(MemberInfo m) => m is Type t ? t.ToString() : (m.DeclaringType?.FullName ?? "<global>") + "::" + m;
string Shape(MethodBase method)
{
    var body = method.GetMethodBody();
    if (body is null) return "NoIL";
    var il = body.GetILAsByteArray()!; var p = 0; var s = new StringBuilder();
    s.Append("locals:").Append(body.InitLocals).Append(':').Append(body.MaxStackSize).Append(':');
    foreach (var l in body.LocalVariables) s.Append(l.LocalType).Append('/').Append(l.IsPinned).Append(';');
    s.AppendLine();
    foreach (var h in body.ExceptionHandlingClauses)
        s.Append(h.Flags).Append(':').Append(h.TryOffset).Append(':').Append(h.TryLength).Append(':')
            .Append(h.HandlerOffset).Append(':').Append(h.HandlerLength).Append(':')
            .Append(h.Flags == ExceptionHandlingClauseOptions.Clause ? h.CatchType?.ToString() : h.Flags == ExceptionHandlingClauseOptions.Filter ? h.FilterOffset : 0).AppendLine();
    while (p < il.Length)
    {
        ushort value = il[p++]; if (value == 0xfe) value = (ushort)(0xfe00 | il[p++]);
        var op = opcodes[value]; s.Append(op.Name).Append(':');
        var size = op.OperandType switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + BitConverter.ToInt32(il, p) * 4,
            _ => 4
        };
        if (op.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok or OperandType.InlineString or OperandType.InlineSig)
        {
            var token = BitConverter.ToInt32(il, p);
            try
            {
                s.Append(op.OperandType == OperandType.InlineString ? JsonSerializer.Serialize(method.Module.ResolveString(token))
                    : op.OperandType == OperandType.InlineSig ? Convert.ToHexString(method.Module.ResolveSignature(token))
                    : Member(method.Module.ResolveMember(token, method.DeclaringType?.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null)!));
            }
            catch (Exception error)
            {
                var reason = Member(method) + ":" + op.Name + ":" + error.GetType().Name;
                unresolved.Add(reason); s.Append("UnresolvedToken:").Append(token);
            }
        }
        else s.Append(Convert.ToHexString(il.AsSpan(p, size)));
        p += size; s.AppendLine();
    }
    return s.ToString();
}
object Inventory(string directory, string name, out Dictionary<string, string> methods)
{
    var path = Path.GetFullPath(Path.Combine(directory, name + ".dll"));
    var context = new AssemblyLoadContext(name + Guid.NewGuid(), true);
    context.Resolving += (_, n) => File.Exists(Path.Combine(directory, n.Name + ".dll"))
        ? context.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(directory, n.Name + ".dll"))) : null;
    var assembly = context.LoadFromAssemblyPath(path);
    methods = new(StringComparer.Ordinal);
    foreach (var type in assembly.GetTypes().Where(Relevant))
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
        {
            var key = Member(method);
            var shapeHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Shape(method))));
            if (!methods.TryAdd(key, shapeHash))
                throw new InvalidDataException("Ambiguous member identity: " + key);
        }
    }
    return new { Path = path, Sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), Mvid = assembly.ManifestModule.ModuleVersionId, Methods = methods.Count };
}
static bool Relevant(Type t)
{
 var n=t.FullName??"";
 return n.Contains("EsDailyArchiveReplay") || n.Contains("EsDailyPreparedHistoryFixture") || n.Contains("EsDailySessionCalculation") || n.Contains("FuturesEmaAccumulator") || n.Contains("FuturesAtrWilderAccumulator") || n.Contains("EsDailyOriginalAsymmetricDetector") || n.Contains("FuturesItiSignalV2Model") || n.Contains("CmeFuturesMarketSessionCalendar") || n.Contains("IMarketSessionCalendar") || n.Contains("EsDailyHistorySession") || n.Contains("EsDailyHistoricalWave") || n.Contains("EsDailyMorningHistoryRow");
}
var reports = new List<object>();
foreach (var name in new[] { "TomasAI.IFM.Domain.Trade", "TomasAI.IFM.Application.Api.Server.Core", "TomasAI.IFM.Domain.MarketData.Analytics", "TomasAI.IFM.Application.MarketData", "TomasAI.IFM.Application.Contracts.Trade" })
{
    var old = Inventory(args[0], name, out var before); var current = Inventory(args[1], name, out var after);
    var added = after.Keys.Except(before.Keys).Order().ToArray();
    var removed = before.Keys.Except(after.Keys).Order().ToArray();
    var changed = before.Keys.Intersect(after.Keys).Where(k => before[k] != after[k]).Order().ToArray();
    reports.Add(new { Name = name, Before = old, After = current, Added = added, Removed = removed, ChangedExisting = changed,
        UnchangedExisting = before.Keys.Intersect(after.Keys).Count(k => before[k] == after[k]),
        SnapshotEconomicMethodCount = before.Keys.Count(k => k.Contains(".Snapshots.Evaluation.", StringComparison.Ordinal)),
        SnapshotEconomicChanges = changed.Where(k => k.Contains(".Snapshots.Evaluation.", StringComparison.Ordinal)).ToArray() });
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
File.WriteAllText(args[2], JsonSerializer.Serialize(new { Schema = "IFM.SP12.PreparedHistoryRelevantIlScope.v1", Reports = reports, Unresolved = unresolved,
    Scope = "Static managed IL inspection only, with metadata tokens normalized to resolved member/string names, locals and exception clauses included. No application constructors/methods invoked. Not a complete behavioral equivalence proof; assembly/module provenance and removed virtual override remain explicit compatibility deltas." }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Inspected five relevant feature owners; unresolved operands {unresolved.Count}");
