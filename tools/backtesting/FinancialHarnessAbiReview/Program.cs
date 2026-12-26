using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
var package=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);using var manifest=JsonDocument.Parse(File.ReadAllBytes(package));var selected=manifest.RootElement.GetProperty("AssemblySelection");var images=new Dictionary<string,Image>(StringComparer.OrdinalIgnoreCase);foreach(var p in selected.EnumerateObject())images[p.Name]=new(p.Value.GetString()!);
try{var review=new Review(images);review.Run();var b=File.ReadAllBytes(package);File.WriteAllBytes(output,JsonSerializer.SerializeToUtf8Bytes(new{Contract="FinancialHarnessSelectedMemberAbi.v1",Package=new{Path=package,Bytes=b.LongLength,Sha256=Convert.ToHexStringLower(SHA256.HashData(b))},review.SourceAssemblies,review.TypeReferences,review.MethodReferences,review.FieldReferences,Failures=review.Failures,Passed=review.Failures.Count==0,Scope="Owned harness metadata to selected IFM/native API types and members; no framework inventory or code execution",NativeStarted=false,PostgresConnected=false}));Console.WriteLine(JsonSerializer.Serialize(new{Output=output,Sources=review.SourceAssemblies.Count,review.TypeReferences,review.MethodReferences,review.FieldReferences,Failures=review.Failures.Count}));return review.Failures.Count==0?0:2;}finally{foreach(var i in images.Values)i.Dispose();}
sealed class Image:IDisposable
{
 readonly FileStream stream;readonly PEReader pe;public readonly MetadataReader M;public readonly string Name;public readonly Dictionary<string,TypeDefinitionHandle> Types=[];
 public Image(string path){stream=File.OpenRead(path);pe=new(stream);M=pe.GetMetadataReader();Name=M.GetString(M.GetAssemblyDefinition().Name);foreach(var h in M.TypeDefinitions)Types[Full(h)]=h;}
 public string Full(TypeDefinitionHandle h){var d=M.GetTypeDefinition(h);var n=M.GetString(d.Name);return d.GetDeclaringType() is var parent&&!parent.IsNil?Full(parent)+"+"+n:(M.GetString(d.Namespace) is var ns&&ns.Length>0?ns+".":"")+n;}
 public void Dispose(){pe.Dispose();stream.Dispose();}
}
sealed record Sig(string Text,string? Assembly=null,string? Name=null,ImmutableArray<Sig> Args=default);
sealed class Provider(Review review,Image image):ISignatureTypeProvider<Sig,object?>
{
 public Sig GetArrayType(Sig t,ArrayShape s)=>new(t.Text+"["+s.Rank+":"+string.Join(",",s.Sizes)+":"+string.Join(",",s.LowerBounds)+"]");
 public Sig GetByReferenceType(Sig t)=>new(t.Text+"&");public Sig GetPointerType(Sig t)=>new(t.Text+"*");public Sig GetSZArrayType(Sig t)=>new(t.Text+"[]");public Sig GetPinnedType(Sig t)=>new(t.Text+" pinned");
 public Sig GetGenericInstantiation(Sig t,ImmutableArray<Sig> a)=>new(t.Text+"<"+string.Join(",",a.Select(x=>x.Text))+">",t.Assembly,t.Name,a);
 public Sig GetGenericMethodParameter(object? c,int n)=>new("!!"+n);public Sig GetGenericTypeParameter(object? c,int n)=>new("!"+n);public Sig GetPrimitiveType(PrimitiveTypeCode c)=>new(c.ToString());
 public Sig GetModifiedType(Sig modifier,Sig t,bool required)=>new(t.Text+(required?" modreq(":" modopt(")+modifier.Text+")");
 public Sig GetFunctionPointerType(MethodSignature<Sig> s)=>new("fn:"+Review.Method(s,[]));
 public Sig GetTypeFromDefinition(MetadataReader r,TypeDefinitionHandle h,byte k)=>new(image.Name+"::"+image.Full(h),image.Name,image.Full(h));
 public Sig GetTypeFromReference(MetadataReader r,TypeReferenceHandle h,byte k)=>review.Reference(image,h);
 public Sig GetTypeFromSpecification(MetadataReader r,object? c,TypeSpecificationHandle h,byte k)=>r.GetTypeSpecification(h).DecodeSignature(this,c);
 public Sig Decode(EntityHandle h)=>h.Kind switch{HandleKind.TypeReference=>GetTypeFromReference(image.M,(TypeReferenceHandle)h,0),HandleKind.TypeDefinition=>GetTypeFromDefinition(image.M,(TypeDefinitionHandle)h,0),HandleKind.TypeSpecification=>GetTypeFromSpecification(image.M,null,(TypeSpecificationHandle)h,0),_=>new("Unsupported:"+h.Kind)};
}
sealed class Review(Dictionary<string,Image> images)
{
 public readonly List<object> Failures=[];public readonly List<string> SourceAssemblies=[];public int TypeReferences,MethodReferences,FieldReferences;
 static bool Harness(string name)=>name.StartsWith("Snapshot",StringComparison.Ordinal)||name.StartsWith("FinancialPretrade",StringComparison.Ordinal)||name=="ResearchNormalPreparation";
 static bool Api(string name)=>Harness(name)||name.StartsWith("TomasAI.IFM.",StringComparison.Ordinal);
 public Sig Reference(Image source,TypeReferenceHandle handle)
 {
  var r=source.M.GetTypeReference(handle);var n=source.M.GetString(r.Name);var ns=source.M.GetString(r.Namespace);string assembly,name;
  if(r.ResolutionScope.Kind==HandleKind.TypeReference){var parent=Reference(source,(TypeReferenceHandle)r.ResolutionScope);assembly=parent.Assembly!;name=parent.Name+"+"+n;}
  else{assembly=r.ResolutionScope.Kind==HandleKind.AssemblyReference?source.M.GetString(source.M.GetAssemblyReference((AssemblyReferenceHandle)r.ResolutionScope).Name):source.Name;name=(ns.Length>0?ns+".":"")+n;}
  return new(assembly+"::"+name,assembly,name);
 }
 (Image Image,TypeDefinitionHandle Type)? Find(Sig type,HashSet<string>? seen=null)
 {
  if(type.Assembly is null||type.Name is null||!images.TryGetValue(type.Assembly,out var image))return null;if(image.Types.TryGetValue(type.Name,out var h))return(image,h);
  seen??=[];if(!seen.Add(type.Assembly+"::"+type.Name))return null;
  foreach(var e in image.M.ExportedTypes){var x=image.M.GetExportedType(e);var n=(image.M.GetString(x.Namespace) is var ns&&ns.Length>0?ns+".":"")+image.M.GetString(x.Name);if(n==type.Name&&x.Implementation.Kind==HandleKind.AssemblyReference){var a=image.M.GetString(image.M.GetAssemblyReference((AssemblyReferenceHandle)x.Implementation).Name);return Find(new(a+"::"+n,a,n),seen);}}
  return null;
 }
 public static string Substitute(string value,ImmutableArray<Sig> args)=>Regex.Replace(value,@"(?<!!)!(\d+)",m=>int.Parse(m.Groups[1].Value) is var n&&!args.IsDefault&&n<args.Length?args[n].Text:m.Value);
 public static string Method(MethodSignature<Sig> s,ImmutableArray<Sig> args)=>s.Header.RawValue+"/"+s.GenericParameterCount+"/"+s.RequiredParameterCount+":"+Substitute(s.ReturnType.Text,args)+"("+string.Join(",",s.ParameterTypes.Select(t=>Substitute(t.Text,args)))+")";
 bool Member(Sig parent,string name,string signature,bool method,HashSet<string> visited)
 {
  var found=Find(parent);if(found is null)return false;var (image,h)=found.Value;if(!visited.Add(image.Name+"::"+image.Full(h)+"/"+parent.Text))return false;var d=image.M.GetTypeDefinition(h);var provider=new Provider(this,image);
  if(method){foreach(var x in d.GetMethods()){var m=image.M.GetMethodDefinition(x);if(image.M.GetString(m.Name)==name&&Method(m.DecodeSignature(provider,null),parent.Args)==signature)return true;}}
  else foreach(var x in d.GetFields()){var f=image.M.GetFieldDefinition(x);if(image.M.GetString(f.Name)==name&&Substitute(f.DecodeSignature(provider,null).Text,parent.Args)==signature)return true;}
  if(name==".ctor"||name==".cctor")return false;
  if(!d.BaseType.IsNil){var b=provider.Decode(d.BaseType);if(!b.Args.IsDefault)b=b with{Args=b.Args.Select(a=>a with{Text=Substitute(a.Text,parent.Args)}).ToImmutableArray()};if(Member(b,name,signature,method,visited))return true;}
  foreach(var it in d.GetInterfaceImplementations()){var t=provider.Decode(image.M.GetInterfaceImplementation(it).Interface);if(Member(t,name,signature,method,visited))return true;}
  return false;
 }
 public void Run()
 {
  foreach(var image in images.Values.Where(i=>Harness(i.Name))){SourceAssemblies.Add(image.Name);var provider=new Provider(this,image);
   foreach(var h in image.M.TypeReferences){var type=Reference(image,h);if(type.Assembly is null||!Api(type.Assembly))continue;TypeReferences++;if(Find(type) is null)Failures.Add(new{Source=image.Name,Kind="MissingType",Target=type.Text});}
   foreach(var h in image.M.MemberReferences){var member=image.M.GetMemberReference(h);if(member.Parent.Kind is not(HandleKind.TypeReference or HandleKind.TypeSpecification or HandleKind.TypeDefinition))continue;var parent=provider.Decode(member.Parent);if(parent.Assembly is null||!Api(parent.Assembly))continue;var name=image.M.GetString(member.Name);var method=member.GetKind()==MemberReferenceKind.Method;var signature=method?Method(member.DecodeMethodSignature(provider,null),parent.Args):Substitute(member.DecodeFieldSignature(provider,null).Text,parent.Args);if(method)MethodReferences++;else FieldReferences++;if(!Member(parent,name,signature,method,[]))Failures.Add(new{Source=image.Name,Kind=method?"MissingMethodOrSignature":"MissingFieldOrSignature",Target=parent.Text,Member=name,Signature=signature});}
  }
 }
}
