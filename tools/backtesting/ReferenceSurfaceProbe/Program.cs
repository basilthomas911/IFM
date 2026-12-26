using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

if(args.Length!=3)throw new ArgumentException("<retained reference assembly> <new candidate assembly> <new evidence.json>");
if(File.Exists(args[2]))throw new IOException("New immutable evidence required");
var prior=Surface(args[0]);var candidate=Surface(args[1]);
var removed=prior.Entries.Except(candidate.Entries).Order().ToArray();var added=candidate.Entries.Except(prior.Entries).Order().ToArray();
var verdict=prior.Identity==candidate.Identity&&removed.Length==0;
var report=new{Schema="IFM.W04.ReferencePublicSurfaceComparison.v1",Reference=Pin(args[0]),Candidate=Pin(args[1]),ReferenceIdentity=prior.Identity,CandidateIdentity=candidate.Identity,ReferenceEntries=prior.Entries.Count,CandidateEntries=candidate.Entries.Count,Removed=removed,Added=added,CompatiblePublicSurface=verdict,Limits="Metadata API compatibility only. Does not establish implementation semantics, history reuse, runtime access coverage or financial acceptance."};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);await using(var file=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(file,report,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);}
Console.WriteLine(JsonSerializer.Serialize(new{verdict,Removed=removed.Length,Added=added.Length,Evidence=Path.GetFullPath(args[2])}));return verdict?0:1;
static object Pin(string path){using var input=File.OpenRead(path);return new{Path=Path.GetFullPath(path),Bytes=input.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(input))};}
static (string Identity,HashSet<string> Entries) Surface(string path)
{
 using var input=File.OpenRead(path);using var pe=new PEReader(input);var r=pe.GetMetadataReader();var provider=new Names();var result=new HashSet<string>(StringComparer.Ordinal);var assembly=r.GetAssemblyDefinition();
 string TypeName(TypeDefinitionHandle h)=>provider.GetTypeFromDefinition(r,h,0);
 bool Visible(TypeDefinitionHandle h){var t=r.GetTypeDefinition(h);var v=t.Attributes&TypeAttributes.VisibilityMask;return v==TypeAttributes.Public||v is TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem&&Visible(t.GetDeclaringType());}
 bool MethodVisible(MethodDefinition m)=>(m.Attributes&MethodAttributes.MemberAccessMask) is MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem;
 foreach(var handle in r.TypeDefinitions)
 {
  var t=r.GetTypeDefinition(handle);if(!Visible(handle))continue;var name=TypeName(handle);
  result.Add("T:"+name+":"+(t.Attributes&(TypeAttributes.Interface|TypeAttributes.Abstract|TypeAttributes.Sealed|TypeAttributes.LayoutMask))+":"+provider.Entity(r,t.BaseType));
  foreach(var impl in t.GetInterfaceImplementations())result.Add("I:"+name+":"+provider.Entity(r,r.GetInterfaceImplementation(impl).Interface));
  foreach(var mh in t.GetMethods())
  {
   var m=r.GetMethodDefinition(mh);if(!MethodVisible(m))continue;
   var s=m.DecodeSignature(provider,null);result.Add("M:"+name+":"+r.GetString(m.Name)+":"+(m.Attributes&(MethodAttributes.MemberAccessMask|MethodAttributes.Static|MethodAttributes.Virtual|MethodAttributes.Abstract|MethodAttributes.Final))+":"+Names.Method(s));
  }
  foreach(var fh in t.GetFields()){var f=r.GetFieldDefinition(fh);if((f.Attributes&FieldAttributes.FieldAccessMask) is FieldAttributes.Public or FieldAttributes.Family or FieldAttributes.FamORAssem)result.Add("F:"+name+":"+r.GetString(f.Name)+":"+(f.Attributes&(FieldAttributes.FieldAccessMask|FieldAttributes.Static|FieldAttributes.InitOnly|FieldAttributes.Literal))+":"+f.DecodeSignature(provider,null));}
 }
 return (r.GetString(assembly.Name)+","+assembly.Version+","+Convert.ToHexString(r.GetBlobBytes(assembly.PublicKey)),result);
}
sealed class Names:ISignatureTypeProvider<string,object?>
{
 public string Entity(MetadataReader r,EntityHandle h)=>h.IsNil?"":h.Kind switch{HandleKind.TypeDefinition=>GetTypeFromDefinition(r,(TypeDefinitionHandle)h,0),HandleKind.TypeReference=>GetTypeFromReference(r,(TypeReferenceHandle)h,0),HandleKind.TypeSpecification=>GetTypeFromSpecification(r,null,(TypeSpecificationHandle)h,0),_=>""};
 public string GetTypeFromDefinition(MetadataReader r,TypeDefinitionHandle h,byte kind){var t=r.GetTypeDefinition(h);var parent=t.GetDeclaringType();return parent.IsNil?r.GetString(t.Namespace)+"."+r.GetString(t.Name):GetTypeFromDefinition(r,parent,0)+"+"+r.GetString(t.Name);}
 public string GetTypeFromReference(MetadataReader r,TypeReferenceHandle h,byte kind){var t=r.GetTypeReference(h);return t.ResolutionScope.Kind==HandleKind.TypeReference?GetTypeFromReference(r,(TypeReferenceHandle)t.ResolutionScope,0)+"+"+r.GetString(t.Name):r.GetString(t.Namespace)+"."+r.GetString(t.Name);}
 public string GetTypeFromSpecification(MetadataReader r,object? context,TypeSpecificationHandle h,byte kind)=>r.GetTypeSpecification(h).DecodeSignature(this,context);
 public string GetArrayType(string e,ArrayShape s)=>e+"["+s.Rank+":"+string.Join(',',s.Sizes)+":"+string.Join(',',s.LowerBounds)+"]";
 public string GetByReferenceType(string e)=>e+"&";public string GetPointerType(string e)=>e+"*";public string GetSZArrayType(string e)=>e+"[]";
 public string GetPrimitiveType(PrimitiveTypeCode c)=>c.ToString();public string GetPinnedType(string e)=>e+" pinned";
 public string GetGenericInstantiation(string t,ImmutableArray<string> a)=>t+"<"+string.Join(',',a)+">";
 public string GetGenericMethodParameter(object? c,int i)=>"!!"+i;public string GetGenericTypeParameter(object? c,int i)=>"!"+i;
 public string GetModifiedType(string m,string u,bool required)=>(required?"modreq(":"modopt(")+m+")"+u;
 public string GetFunctionPointerType(MethodSignature<string> s)=>"fn("+Method(s)+")";
 public static string Method(MethodSignature<string> s)=>s.Header.RawValue+":"+s.GenericParameterCount+":"+s.ReturnType+"("+string.Join(',',s.ParameterTypes)+")";
}
