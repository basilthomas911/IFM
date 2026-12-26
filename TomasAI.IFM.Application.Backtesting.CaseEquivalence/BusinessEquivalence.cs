using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
namespace TomasAI.IFM.Application.Backtesting.CaseEquivalence;

public sealed record EvidenceField(string Role,string Path);
public sealed record IdentityDefinition(string Role,string Path,string Kind,string CausalRole,string[] CausalKeys);
public sealed record IdentityReference(string Role,string Path,string Kind);
public sealed record EnvironmentalExclusion(string Role,string Path,string Category);
public sealed record FloatingComparison(string AssertionId,string Role,string Path,string ProducerVersionPath,string ProducerVersion,string AbsoluteTolerance,string RelativeTolerance);
public sealed record EquivalenceProfile(string Schema,int Version,string AssertionsSha256,IdentityDefinition[] IdDefinitions,IdentityReference[] IdReferences,EnvironmentalExclusion[] Exclusions,FloatingComparison[] FloatTolerances);
public sealed record FieldDifference(string Role,string Path,string Code,string? Left,string? Right);
public sealed record IdentityAudit(string Run,string Role,string Path,string Kind,string CausalRole,string Raw,string Normalized,JsonObject CausalEvidence,bool IsDefinition=true);
public sealed record ExclusionAudit(string Run,string Role,string Path,string Category,JsonNode? Raw);
public sealed record EquivalenceResult(bool Equivalent,string ProfileSha256,string AssertionsSha256,string LeftRawSha256,string RightRawSha256,JsonObject LeftNormalized,JsonObject RightNormalized,IdentityAudit[] IdMap,ExclusionAudit[] ExcludedFields,FieldDifference[] Differences)
{
 public string Scope=>"BusinessEquivalence.v1_ComponentComparisonOnly";
 public bool LifecycleQualified=>false;
}

/// <summary>Comparison is offline and pure. Profile trust is an independent caller selection, never inferred from embedded JSON.</summary>
public sealed class BusinessEquivalence
{
 const int MaxBytes=4*1024*1024,MaxNodes=100000;
 static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,MaxDepth=32};
 static readonly HashSet<string> Kinds=new(StringComparer.Ordinal){"Run","Workflow","Order","Grant","Operation","SourceEvent","Position","Transaction"};
 static readonly Dictionary<string,string[]> ExcludedNames=new(StringComparer.Ordinal)
 {
  ["PhysicalDuration"]=["physicalDurationMs","wallElapsedMs","cpuMs","allocationBytes"],
  ["ProcessId"]=["processId","pid"],
  ["EnvironmentBinding"]=["host","port","endpoint","databaseName","physicalDirectory"],
  ["PhysicalLog"]=["physicalLog"]
 };
 readonly EquivalenceProfile profile;readonly JsonObject assertions;readonly string profileHash;readonly HashSet<string> roles;
 public BusinessEquivalence(byte[] profileBytes,string trustedProfileSha256,byte[] assertionsBytes)
 {
  profileHash=Hash(profileBytes);if(!ValidHash(trustedProfileSha256)||profileHash!=trustedProfileSha256)throw new InvalidDataException("EQUIVALENCE.PROFILE_NOT_PINNED");
  _=Parse(profileBytes);profile=JsonSerializer.Deserialize<EquivalenceProfile>(profileBytes,Json)??throw new InvalidDataException("EQUIVALENCE.PROFILE_REQUIRED");
  assertions=CaseContractValidator.Validate(assertionsBytes,"Assertions.v1").Document;
  if(profile.Schema!="BusinessEquivalence.v1"||profile.Version!=1||profile.AssertionsSha256!=Hash(assertionsBytes))throw new InvalidDataException("EQUIVALENCE.ASSERTIONS_PIN");
  roles=assertions["evidenceRoles"]!.AsArray().Select(n=>n!["role"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
  ValidateProfile();
 }
 public static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 static bool StringValue(JsonNode? node,string expected)=>node is JsonValue v&&v.TryGetValue<string>(out var value)&&value==expected;
 static bool BusinessName(string leaf)=>new[]{"money","cash","fee","pnl","price","quantity","side","state","policy","instrument","rule","outcome","offset","sequence","timestamp","occurredat","exposure","capital","margin","fund"}.Any(token=>leaf.Contains(token,StringComparison.OrdinalIgnoreCase));
 static bool IdentityPath(string kind,string path)
 {
  if(!Kinds.Contains(kind))return false;var leaf=Parts(path)[^1];if(leaf=="id")return true;
  var names=kind switch{"Run"=>new[]{"runId"},"Workflow"=>new[]{"workflowId","workflowUpdateId","strategyUpdateId"},"Order"=>new[]{"orderId","openingOrderId","closingOrderId","parentOrderId","brokerOrderId","clientOrderId"},"Grant"=>new[]{"grantId","submissionGrantId"},"Operation"=>new[]{"operationId","financialOperationId","openingOperationId","closingOperationId","parentOperationId"},"Transaction"=>new[]{"transactionId","parentTransactionId"},"SourceEvent"=>new[]{"sourceEventId","eventId","itiSignalId"},"Position"=>new[]{"positionId"},_=>Array.Empty<string>()};return names.Contains(leaf,StringComparer.OrdinalIgnoreCase);
 }
 static bool ValidHash(string s)=>s is{Length:64}&&s.All(char.IsAsciiHexDigitLower);
 void ValidateProfile()
 {
  if(profile.IdDefinitions is null||profile.IdReferences is null||profile.Exclusions is null||profile.FloatTolerances is null||profile.IdDefinitions.Length>512||profile.IdReferences.Length>1024||profile.Exclusions.Length>128||profile.FloatTolerances.Length>128)throw new InvalidDataException("EQUIVALENCE.POLICY_BOUNDS");
  var paths=new List<EvidenceField>();
  void Field(string role,string path){if(!roles.Contains(role))throw new InvalidDataException("EQUIVALENCE.UNKNOWN_EVIDENCE_ROLE");Pointer(path);if(paths.Any(p=>p.Role==role&&Overlap(p.Path,path)))throw new InvalidDataException("EQUIVALENCE.OVERLAPPING_POLICIES");paths.Add(new(role,path));}
  foreach(var d in profile.IdDefinitions)
  {
   Field(d.Role,d.Path);if(!IdentityPath(d.Kind,d.Path)||string.IsNullOrWhiteSpace(d.CausalRole)||d.CausalRole.Length>128||!System.Text.RegularExpressions.Regex.IsMatch(d.CausalRole,@"^[A-Za-z0-9][A-Za-z0-9._:-]*$")||d.CausalKeys is not{Length:>0 and <=16})throw new InvalidDataException("EQUIVALENCE.CAUSAL_ROLE_REQUIRED");
   if(d.CausalKeys.Distinct(StringComparer.Ordinal).Count()!=d.CausalKeys.Length)throw new InvalidDataException("EQUIVALENCE.DUPLICATE_CAUSAL_KEY");
   foreach(var key in d.CausalKeys){Pointer(key);if(key.Count(c=>c=='*')!=d.Path.Count(c=>c=='*'))throw new InvalidDataException("EQUIVALENCE.CAUSAL_KEY_BINDING");}
  }
  foreach(var d in profile.IdReferences){Field(d.Role,d.Path);if(!IdentityPath(d.Kind,d.Path))throw new InvalidDataException("EQUIVALENCE.ID_KIND_OR_SEMANTIC_FIELD");}
  foreach(var e in profile.Exclusions)
  {
   Field(e.Role,e.Path);if(!ExcludedNames.TryGetValue(e.Category,out var allowed)||!allowed.Contains(Parts(e.Path)[^1],StringComparer.Ordinal))throw new InvalidDataException("EQUIVALENCE.BUSINESS_EXCLUSION_FORBIDDEN");
  }
  foreach(var f in profile.FloatTolerances)
  {
   Field(f.Role,f.Path);Pointer(f.ProducerVersionPath);if(BusinessName(Parts(f.Path)[^1]))throw new InvalidDataException("EQUIVALENCE.BUSINESS_TOLERANCE_FORBIDDEN");if(string.IsNullOrWhiteSpace(f.ProducerVersion)||f.ProducerVersion.Length>256||(f.ProducerVersionPath.Contains('*')||f.Path.Contains('*')))throw new InvalidDataException("EQUIVALENCE.PRODUCER_VERSION_REQUIRED");
   var a=assertions["assertions"]!.AsArray().SingleOrDefault(n=>n!["id"]!.GetValue<string>()==f.AssertionId)??throw new InvalidDataException("EQUIVALENCE.METRIC_ASSERTION_REQUIRED");
   if(a["actual"]!["sourceRole"]!.GetValue<string>()!=f.Role||a["actual"]!["field"]!.GetValue<string>()!=f.Path||a["comparator"]!.GetValue<string>()!="AbsoluteTolerance"||a["expected"]!["type"]!.GetValue<string>()!="Decimal"||a["expected"]!["unit"]!.GetValue<string>() is not("Fraction" or "Percentage")||a["expected"]!["financialRole"] is not null)throw new InvalidDataException("EQUIVALENCE.BUSINESS_TOLERANCE_FORBIDDEN");
   _=Tolerance(f.AbsoluteTolerance);if(Tolerance(f.RelativeTolerance)>1)throw new InvalidDataException("EQUIVALENCE.RELATIVE_TOLERANCE_BOUND");
   if(paths.Any(p=>p.Role==f.Role&&Overlap(p.Path,f.ProducerVersionPath)))throw new InvalidDataException("EQUIVALENCE.PRODUCER_VERSION_MUST_REMAIN_EXACT");
  }
  foreach(var d in profile.IdDefinitions)foreach(var key in d.CausalKeys)if(paths.Any(p=>p.Role==d.Role&&Overlap(p.Path,key)))throw new InvalidDataException("EQUIVALENCE.CAUSAL_KEY_MUST_REMAIN_EXACT");
  foreach(var a in assertions["assertions"]!.AsArray())
  {
   var role=a!["actual"]!["sourceRole"]!.GetValue<string>();var field=a["actual"]!["field"]!.GetValue<string>();
   if(a["operator"]!.GetValue<string>() is not("Count" or "ExactlyOnce" or "NoUnexpected")&&(profile.Exclusions.Any(e=>e.Role==role&&Overlap(e.Path,field))||profile.IdDefinitions.Any(e=>e.Role==role&&Overlap(e.Path,field))||profile.IdReferences.Any(e=>e.Role==role&&Overlap(e.Path,field))))throw new InvalidDataException("EQUIVALENCE.ASSERTED_BUSINESS_FIELD_NORMALIZED");
  }
 }
 public EquivalenceResult Compare(byte[] leftBytes,byte[] rightBytes)
 {
  var left=Parse(leftBytes);var right=Parse(rightBytes);var differences=new List<FieldDifference>();var map=new List<IdentityAudit>();var exclusions=new List<ExclusionAudit>();
  foreach(var (node,label) in new[]{(left,"Left"),(right,"Right")})
  {
   foreach(var role in node.Select(p=>p.Key).Union(roles,StringComparer.Ordinal))if(!roles.Contains(role)||!node.ContainsKey(role))differences.Add(new(role,"",label+".EVIDENCE_ROLE_MISMATCH",null,null));
   foreach(var assertion in assertions["assertions"]!.AsArray())
   {var actual=assertion!["actual"]!;var role=actual["sourceRole"]!.GetValue<string>();var path=actual["field"]!.GetValue<string>();if(!Try(node[role],path,out var required)||required is null)differences.Add(new(role,path,label+".REQUIRED_ASSERTION_EVIDENCE_MISSING",null,null));}
  }
  var leftMap=Normalize(left,"Left",differences,map,exclusions);var rightMap=Normalize(right,"Right",differences,map,exclusions);
  foreach(var canonical in leftMap.Values.Union(rightMap.Values,StringComparer.Ordinal))if(!leftMap.Values.Contains(canonical)||!rightMap.Values.Contains(canonical))differences.Add(new("",canonical,"CAUSAL_ID_ROLE_MISMATCH",null,null));
  foreach(var raw in leftMap.Keys.Intersect(rightMap.Keys,StringComparer.Ordinal))differences.Add(new("","","GENERATED_ID_REUSED_ACROSS_RUNS",raw,raw));
  foreach(var role in left.Select(p=>p.Key).Union(right.Select(p=>p.Key),StringComparer.Ordinal).Order(StringComparer.Ordinal))CompareNode(role,"",left[role],right[role],differences,left,right);
  return new(differences.Count==0,profileHash,profile.AssertionsSha256,Hash(leftBytes),Hash(rightBytes),left,right,map.ToArray(),exclusions.ToArray(),differences.ToArray());
 }
 Dictionary<string,string> Normalize(JsonObject evidence,string run,List<FieldDifference> diffs,List<IdentityAudit> audit,List<ExclusionAudit> exclusions)
 {
  var rawToCanonical=new Dictionary<string,string>(StringComparer.Ordinal);var canonicalSet=new HashSet<string>(StringComparer.Ordinal);
  var definitions=new List<(IdentityDefinition Rule,Match Match,string Raw,string Canonical,JsonObject Keys)>();
  foreach(var d in profile.IdDefinitions)
  {
   var matches=Expand(evidence[d.Role],d.Path);if(matches.Count==0)diffs.Add(new(d.Role,d.Path,run+".ID_DEFINITION_MISSING",null,null));
   foreach(var m in matches)
   {
    if(m.Value is not JsonValue||!m.Value.AsValue().TryGetValue<string>(out var raw)||string.IsNullOrWhiteSpace(raw)||raw.Length>512||raw.StartsWith("@ifm-id:",StringComparison.Ordinal)){diffs.Add(new(d.Role,m.Path,run+".INVALID_GENERATED_ID",m.Value?.ToJsonString(),null));continue;}
    var keys=new JsonObject();var valid=true;
    foreach(var key in d.CausalKeys){var bound=Bind(key,m.Indices);if(!Try(evidence[d.Role],bound,out var value)||value is not JsonValue){diffs.Add(new(d.Role,bound,run+".CAUSAL_KEY_MISSING_OR_NONSCALAR",null,null));valid=false;}else keys[bound]=value.DeepClone();}
    if(!valid)continue;var canonical="@ifm-id:"+d.Kind+":"+d.CausalRole+":"+CausalHash(keys);
    if(!rawToCanonical.TryAdd(raw,canonical)||!canonicalSet.Add(canonical)){diffs.Add(new(d.Role,m.Path,run+".NON_BIJECTIVE_ID_DEFINITION",raw,canonical));continue;}
    definitions.Add((d,m,raw,canonical,keys));
   }
  }
  // Resolve every reference against original values before replacing any definition.
  foreach(var d in profile.IdReferences)
  {
   var matches=Expand(evidence[d.Role],d.Path);if(matches.Count==0)diffs.Add(new(d.Role,d.Path,run+".ID_REFERENCE_MISSING",null,null));
   foreach(var m in matches)
   {
    var raw=m.Value is JsonValue v&&v.TryGetValue<string>(out var s)?s:null;
    if(raw is null||!rawToCanonical.TryGetValue(raw,out var canonical)||!canonical.StartsWith("@ifm-id:"+d.Kind+":",StringComparison.Ordinal)){diffs.Add(new(d.Role,m.Path,run+".DANGLING_OR_WRONG_KIND_REFERENCE",raw,null));continue;}
    var definition=definitions.Single(x=>x.Raw==raw);audit.Add(new(run,d.Role,m.Path,d.Kind,definition.Rule.CausalRole,raw,canonical,(JsonObject)definition.Keys.DeepClone(),false));
    Set(evidence[d.Role]!,m.Path,JsonValue.Create(canonical));
   }
  }
  foreach(var (d,m,raw,canonical,keys) in definitions){Set(evidence[d.Role]!,m.Path,JsonValue.Create(canonical));audit.Add(new(run,d.Role,m.Path,d.Kind,d.CausalRole,raw,canonical,keys));}
  foreach(var e in profile.Exclusions)
  {
   foreach(var m in Expand(evidence[e.Role],e.Path))
   {
    if(m.Value is not JsonValue){diffs.Add(new(e.Role,m.Path,run+".ENVIRONMENT_EXCLUSION_MUST_BE_SCALAR",m.Value?.ToJsonString(),null));continue;}
    exclusions.Add(new(run,e.Role,m.Path,e.Category,m.Value.DeepClone()));Set(evidence[e.Role]!,m.Path,JsonValue.Create("@ifm-excluded:"+e.Category));
   }
  }
  return rawToCanonical;
 }
 void CompareNode(string role,string path,JsonNode? left,JsonNode? right,List<FieldDifference> diffs,JsonObject leftEvidence,JsonObject rightEvidence)
 {
  void Difference(string code)=>diffs.Add(new(role,path,code,left?.ToJsonString(),right?.ToJsonString()));
  if(left is JsonObject lo&&right is JsonObject ro){foreach(var key in lo.Select(p=>p.Key).Union(ro.Select(p=>p.Key),StringComparer.Ordinal).Order(StringComparer.Ordinal)){if(!lo.ContainsKey(key)||!ro.ContainsKey(key)){diffs.Add(new(role,path+"/"+Escape(key),"FIELD_PRESENCE",lo[key]?.ToJsonString(),ro[key]?.ToJsonString()));continue;}CompareNode(role,path+"/"+Escape(key),lo[key],ro[key],diffs,leftEvidence,rightEvidence);}return;}
  if(left is JsonArray la&&right is JsonArray ra){if(la.Count!=ra.Count)Difference("ARRAY_MULTIPLICITY");for(var i=0;i<Math.Min(la.Count,ra.Count);i++)CompareNode(role,path+"/"+i,la[i],ra[i],diffs,leftEvidence,rightEvidence);return;}
  var tolerance=profile.FloatTolerances.SingleOrDefault(f=>f.Role==role&&f.Path==path);
  if(tolerance is not null)
  {
   // The producer check is performed against the untouched version field, which cannot itself be excluded.
   if(!Try(leftEvidence[role],tolerance.ProducerVersionPath,out var lv)||!Try(rightEvidence[role],tolerance.ProducerVersionPath,out var rv)||!StringValue(lv,tolerance.ProducerVersion)||!StringValue(rv,tolerance.ProducerVersion)){Difference("PRODUCER_VERSION_MISMATCH");return;}
   if(!Metric(left,out var a)||!Metric(right,out var b)){Difference("FLOAT_NOT_FINITE");return;}
   var abs=Rational(tolerance.AbsoluteTolerance);var rel=Rational(tolerance.RelativeTolerance);var magnitude=Greater(Abs(a),Abs(b));var relative=(rel.Numerator*magnitude.Numerator,rel.Denominator*magnitude.Denominator);var bound=Greater(abs,relative);var difference=(BigInteger.Abs(a.Numerator*b.Denominator-b.Numerator*a.Denominator),a.Denominator*b.Denominator);if(RationalCompare(difference,bound)>0)Difference("FLOAT_TOLERANCE");return;
  }
  var typed=assertions["assertions"]!.AsArray().Any(a=>a!["actual"]!["sourceRole"]!.GetValue<string>()==role&&a["actual"]!["field"]!.GetValue<string>()==path&&a["expected"]!["type"]!.GetValue<string>() is "Decimal" or "Integer"&&a["operator"]!.GetValue<string>()=="Equals");
  if(typed){if(!ScalarDecimal(left,out var exactLeft)||!ScalarDecimal(right,out var exactRight)){Difference("INVALID_TYPED_BUSINESS_VALUE");return;}var l=Rational(exactLeft);var r=Rational(exactRight);var integer=assertions["assertions"]!.AsArray().Any(a=>a!["actual"]!["sourceRole"]!.GetValue<string>()==role&&a["actual"]!["field"]!.GetValue<string>()==path&&a["expected"]!["type"]!.GetValue<string>()=="Integer");if(integer&&(l.Denominator!=BigInteger.One||r.Denominator!=BigInteger.One)){Difference("INVALID_INTEGRAL_QUANTITY");return;}if(l!=r)Difference("EXACT_TYPED_DECIMAL");return;}
  if(!Exact(left,right))Difference("EXACT_VALUE");
 }
 static string CausalHash(JsonObject keys)
 {
  var values=keys.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>{using var doc=JsonDocument.Parse(x.Value!.ToJsonString());var v=doc.RootElement;return new[]{x.Key,v.ValueKind==JsonValueKind.Number?"number:"+Rational(v.GetRawText()):v.ValueKind+":"+v.GetRawText()};});
  return Hash(JsonSerializer.SerializeToUtf8Bytes(values));
 }
 static bool ScalarDecimal(JsonNode? node,out string text)
 {
  var isString=node is JsonValue v&&v.TryGetValue<string>(out _);text=isString?node!.GetValue<string>():node?.ToJsonString()??"";return text.Length<=128&&System.Text.RegularExpressions.Regex.IsMatch(text,isString?@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?$":@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$");
 }
 static bool Exact(JsonNode? left,JsonNode? right)
 {
  if(left is null||right is null)return left is null&&right is null;
  if(left is JsonValue&&right is JsonValue)
  {
   using var l=JsonDocument.Parse(left.ToJsonString());using var r=JsonDocument.Parse(right.ToJsonString());
   if(l.RootElement.ValueKind==JsonValueKind.Number&&r.RootElement.ValueKind==JsonValueKind.Number)return Rational(l.RootElement.GetRawText())==Rational(r.RootElement.GetRawText());
  }
  return JsonNode.DeepEquals(left,right);
 }
 static (BigInteger Numerator,BigInteger Denominator) Rational(string text)
 {
  if(text.Length>1024)throw new InvalidDataException("EQUIVALENCE.NUMBER_BOUND");var parts=text.Split(['e','E']);var exponent=parts.Length==2?int.Parse(parts[1],CultureInfo.InvariantCulture):0;var mantissa=parts[0];var dot=mantissa.IndexOf('.');var scale=(dot<0?0:mantissa.Length-dot-1)-exponent;if(Math.Abs((long)scale)>10000)throw new InvalidDataException("EQUIVALENCE.NUMBER_BOUND");var n=BigInteger.Parse(mantissa.Replace(".",""),CultureInfo.InvariantCulture);var d=BigInteger.One;if(scale>0)d=BigInteger.Pow(10,scale);else n*=BigInteger.Pow(10,-scale);var gcd=BigInteger.GreatestCommonDivisor(BigInteger.Abs(n),d);return(n/gcd,d/gcd);
 }
 static (BigInteger Numerator,BigInteger Denominator) Abs((BigInteger Numerator,BigInteger Denominator) x)=>(BigInteger.Abs(x.Numerator),x.Denominator);
 static int RationalCompare((BigInteger Numerator,BigInteger Denominator) a,(BigInteger Numerator,BigInteger Denominator) b)=>(a.Numerator*b.Denominator).CompareTo(b.Numerator*a.Denominator);
 static (BigInteger Numerator,BigInteger Denominator) Greater((BigInteger Numerator,BigInteger Denominator) a,(BigInteger Numerator,BigInteger Denominator) b)=>RationalCompare(a,b)>=0?a:b;
 static bool Metric(JsonNode? node,out (BigInteger Numerator,BigInteger Denominator) value)
 {var text=node is JsonValue v&&v.TryGetValue<string>(out var s)?s:node?.ToJsonString()??"";value=default;if(text.Length>128||!System.Text.RegularExpressions.Regex.IsMatch(text,@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$")||!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)||!double.IsFinite(number))return false;value=Rational(text);return true;}
 static double Tolerance(string value){if(value.Length>128||!System.Text.RegularExpressions.Regex.IsMatch(value,@"^(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$")||!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var x)||!double.IsFinite(x)||x<0)throw new InvalidDataException("EQUIVALENCE.FINITE_NONNEGATIVE_TOLERANCE_REQUIRED");return x;}
 static JsonObject Parse(byte[] bytes)
 {
  if(bytes.Length is <2 or >MaxBytes)throw new InvalidDataException("EQUIVALENCE.DOCUMENT_BOUND");var reader=new Utf8JsonReader(bytes,new JsonReaderOptions{MaxDepth=32});var stack=new Stack<HashSet<string>>();var nodes=0;
  while(reader.Read()){if(++nodes>MaxNodes)throw new InvalidDataException("EQUIVALENCE.NODE_BOUND");if(reader.TokenType==JsonTokenType.StartObject)stack.Push(new(StringComparer.Ordinal));else if(reader.TokenType==JsonTokenType.EndObject)stack.Pop();else if(reader.TokenType==JsonTokenType.PropertyName&&!stack.Peek().Add(reader.GetString()!))throw new InvalidDataException("EQUIVALENCE.DUPLICATE_MEMBER");}
  return JsonNode.Parse(bytes,documentOptions:new(){MaxDepth=32}) as JsonObject??throw new InvalidDataException("EQUIVALENCE.OBJECT_REQUIRED");
 }
 sealed record Match(string Path,JsonNode? Value,string[] Indices);
 static List<Match> Expand(JsonNode? root,string pattern)
 {
  var output=new List<Match>();var parts=Parts(pattern);void Walk(JsonNode? n,int depth,string path,List<string> indices)
  {
   if(depth==parts.Length){output.Add(new(path,n,indices.ToArray()));return;}
   var part=parts[depth];if(part=="*"){if(n is not JsonArray array)return;for(var i=0;i<array.Count;i++){indices.Add(i.ToString(CultureInfo.InvariantCulture));Walk(array[i],depth+1,path+"/"+i,indices);indices.RemoveAt(indices.Count-1);}}
   else if(n is JsonObject obj&&obj.TryGetPropertyValue(part,out var value))Walk(value,depth+1,path+"/"+Escape(part),indices);
   else if(n is JsonArray a&&int.TryParse(part,out var i)&&i>=0&&i<a.Count)Walk(a[i],depth+1,path+"/"+i,indices);
  }Walk(root,0,"",[]);return output;
 }
 static string Bind(string pattern,string[] indices){var i=0;return "/"+string.Join('/',Parts(pattern).Select(p=>p=="*"?indices[i++]:Escape(p)));}
 static bool Try(JsonNode? root,string path,out JsonNode? value){var matches=Expand(root,path);value=matches.Count==1?matches[0].Value:null;return matches.Count==1;}
 static void Set(JsonNode root,string path,JsonNode? value){var parts=Parts(path);var parent=root;foreach(var part in parts[..^1])parent=parent is JsonArray a?a[int.Parse(part,CultureInfo.InvariantCulture)]!:parent[part]!;if(parent is JsonArray array)array[int.Parse(parts[^1],CultureInfo.InvariantCulture)]=value;else parent[parts[^1]]=value;}
 static string Escape(string s)=>s.Replace("~","~0").Replace("/","~1");
 static string[] Parts(string s)=>s[1..].Split('/').Select(p=>p.Replace("~1","/").Replace("~0","~")).ToArray();
 static void Pointer(string s){if(string.IsNullOrEmpty(s)||s.Length>256||s[0]!='/'||s.EndsWith('/')||s.Contains("//")||s.Contains("~")&&!System.Text.RegularExpressions.Regex.IsMatch(s,"^(?:[^~]|~[01])*$"))throw new InvalidDataException("EQUIVALENCE.JSON_POINTER");}
 static bool Overlap(string a,string b){var x=Parts(a);var y=Parts(b);for(var i=0;i<Math.Min(x.Length,y.Length);i++)if(x[i]!="*"&&y[i]!="*"&&x[i]!=y[i])return false;return true;}
}
