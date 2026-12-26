using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
if(args.Length!=4)throw new ArgumentException("<frozen Core DLL> <selected CaseAccess DLL> <expected Core SHA> <new evidence.json>");
var corePath=Path.GetFullPath(args[0]);var guardPath=Path.GetFullPath(args[1]);var output=Path.GetFullPath(args[3]);if(File.Exists(output))throw new IOException("New evidence path required");
using var coreFile=new FileStream(corePath,FileMode.Open,FileAccess.Read,FileShare.Read);var before=Convert.ToHexStringLower(SHA256.HashData(coreFile));if(before!=args[2])throw new InvalidDataException("Frozen producer identity changed");coreFile.Position=0;
using var guardFile=new FileStream(guardPath,FileMode.Open,FileAccess.Read,FileShare.Read);var guardSha=Convert.ToHexStringLower(SHA256.HashData(guardFile));guardFile.Position=0;
using var corePe=new PEReader(coreFile,PEStreamOptions.LeaveOpen);using var guardPe=new PEReader(guardFile,PEStreamOptions.LeaveOpen);var core=corePe.GetMetadataReader();var guard=guardPe.GetMetadataReader();var provider=new Signatures();
var definitions=guard.TypeDefinitions.ToDictionary(h=>provider.GetTypeFromDefinition(guard,h,0),h=>h,StringComparer.Ordinal);var rows=new List<object>();var missing=new List<string>();
foreach(var h in core.MemberReferences)
{
 var member=core.GetMemberReference(h);string type=member.Parent.Kind switch{HandleKind.TypeReference=>provider.GetTypeFromReference(core,(TypeReferenceHandle)member.Parent,0),HandleKind.TypeSpecification=>provider.GetTypeFromSpecification(core,null,(TypeSpecificationHandle)member.Parent,0),_=>""};
 if(!type.StartsWith("TomasAI.IFM.Application.Backtesting.CaseAccess.",StringComparison.Ordinal))continue;
 var name=core.GetString(member.Name);bool found=false;string signature;
 if(member.GetKind()==MemberReferenceKind.Method)
 {
  signature=Signatures.Method(member.DecodeMethodSignature(provider,null));
  if(definitions.TryGetValue(type,out var definition))found=guard.GetTypeDefinition(definition).GetMethods().Any(m=>{var value=guard.GetMethodDefinition(m);return guard.GetString(value.Name)==name&&Signatures.Method(value.DecodeSignature(provider,null))==signature;});
 }
 else
 {
  signature=member.DecodeFieldSignature(provider,null);
  if(definitions.TryGetValue(type,out var definition))found=guard.GetTypeDefinition(definition).GetFields().Any(f=>{var value=guard.GetFieldDefinition(f);return guard.GetString(value.Name)==name&&value.DecodeSignature(provider,null)==signature;});
 }
 rows.Add(new{Type=type,Member=name,Signature=signature,Resolved=found});if(!found)missing.Add(type+"."+name+":"+signature);
}
if(rows.Count==0)throw new InvalidDataException("No guarded references observed; cannot claim ABI proof");
coreFile.Position=0;var after=Convert.ToHexStringLower(SHA256.HashData(coreFile));if(before!=after)throw new InvalidDataException("Frozen producer changed during observation");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);using var result=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);JsonSerializer.Serialize(result,new{Schema="IFM.FrozenCoreSelectedGuardMemberResolution.v1",Status=missing.Count==0?"Passed":"Failed",Scope="ActualPEMemberReferencesOnly_NoAssemblyExecution",CorePath=corePath,CoreSha256=before,SelectedGuardPath=guardPath,SelectedGuardSha256=guardSha,References=rows,Missing=missing,CoreBytesUnchanged=before==after,CoreRebuilt=false,ApplicationStarted=false,FinancialLifecycleExecuted=false},new JsonSerializerOptions{WriteIndented=true});result.Flush(true);Console.WriteLine(JsonSerializer.Serialize(new{Status=missing.Count==0?"Passed":"Failed",References=rows.Count,Missing=missing.Count,CoreBytesUnchanged=true,CoreRebuilt=false}));return missing.Count==0?0:2;
sealed class Signatures:ISignatureTypeProvider<string,object?>
{
 public static string Method(MethodSignature<string> s)=>$"{s.Header.IsInstance}:{s.GenericParameterCount}:{s.ReturnType}({string.Join(',',s.ParameterTypes)})";
 public string GetArrayType(string t,ArrayShape s)=>t+"["+s.Rank+"]";public string GetByReferenceType(string t)=>t+"&";public string GetFunctionPointerType(MethodSignature<string> s)=>"fn:"+Method(s);
 public string GetGenericInstantiation(string t,ImmutableArray<string> a)=>t+"<"+string.Join(',',a)+">";public string GetGenericMethodParameter(object? c,int i)=>"!!"+i;public string GetGenericTypeParameter(object? c,int i)=>"!"+i;
 public string GetModifiedType(string m,string t,bool r)=>t+(r?" modreq(":" modopt(")+m+")";public string GetPinnedType(string t)=>t+" pinned";public string GetPointerType(string t)=>t+"*";public string GetPrimitiveType(PrimitiveTypeCode c)=>c.ToString();public string GetSZArrayType(string t)=>t+"[]";
 public string GetTypeFromDefinition(MetadataReader r,TypeDefinitionHandle h,byte k){var t=r.GetTypeDefinition(h);return !t.GetDeclaringType().IsNil?GetTypeFromDefinition(r,t.GetDeclaringType(),k)+"+"+r.GetString(t.Name):r.GetString(t.Namespace)+"."+r.GetString(t.Name);}
 public string GetTypeFromReference(MetadataReader r,TypeReferenceHandle h,byte k){var t=r.GetTypeReference(h);return t.ResolutionScope.Kind==HandleKind.TypeReference?GetTypeFromReference(r,(TypeReferenceHandle)t.ResolutionScope,k)+"+"+r.GetString(t.Name):r.GetString(t.Namespace)+"."+r.GetString(t.Name);}
 public string GetTypeFromSpecification(MetadataReader r,object? c,TypeSpecificationHandle h,byte k)=>r.GetTypeSpecification(h).DecodeSignature(this,c);
}
