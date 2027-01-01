using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

public sealed record NormalNatsContractRoute(string AssemblyPath,string AssemblySha256,string TypeName,string[] DirectInterfaces,string? ActorType,string Actor,string Verb,string? SubjectPattern);
/// <summary>Reads actual compiled literal routing contracts without loading application types, running constructors or starting DI.</summary>
public static class NormalNatsContractRoster
{
 public static IReadOnlyList<NormalNatsContractRoute> Read(IEnumerable<string> explicitlySelectedAssemblies)
 {
  var output=new List<NormalNatsContractRoute>();
  foreach(var path in explicitlySelectedAssemblies.Order(StringComparer.Ordinal))
  {
   if(!Path.IsPathFullyQualified(path))throw new InvalidDataException("ACCESS.NATS.ROSTER_ABSOLUTE_ASSEMBLY_REQUIRED");
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);var sha=Convert.ToHexStringLower(SHA256.HashData(stream));stream.Position=0;using var pe=new PEReader(stream);
   if(!pe.HasMetadata)throw new InvalidDataException("ACCESS.NATS.ROSTER_MANAGED_ASSEMBLY_REQUIRED");var metadata=pe.GetMetadataReader();
   foreach(var handle in metadata.TypeDefinitions)
   {
    var type=metadata.GetTypeDefinition(handle);string? actor=null,verb=null;
    foreach(var fieldHandle in type.GetFields())
    {
     var field=metadata.GetFieldDefinition(fieldHandle);var name=metadata.GetString(field.Name);if(name is not("Actor" or "Verb"))continue;
     var constant=field.GetDefaultValue();if(constant.IsNil)continue;var value=metadata.GetConstant(constant);if(value.TypeCode!=ConstantTypeCode.String)continue;
     var text=Encoding.Unicode.GetString(metadata.GetBlobBytes(value.Value));if(name=="Actor")actor=text;else verb=text;
    }
    if(actor is null||verb is null)continue;
    var interfaces=AllInterfaces(metadata,type).Distinct().ToArray();
    var kind=interfaces.Any(n=>n=="ICommand"||n.StartsWith("ICommand`",StringComparison.Ordinal))?"Command":interfaces.Any(n=>n=="IQuery"||n.StartsWith("IQuery`",StringComparison.Ordinal))?"Query":interfaces.Any(n=>n=="IEvent"||n.StartsWith("IEvent`",StringComparison.Ordinal))?"Event":null;
    if(actor.Length==0||verb.Length==0||actor.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||c is '.' or '*' or '>')||verb.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||c is '.' or '*' or '>'))throw new InvalidDataException("ACCESS.NATS.ROSTER_INVALID_LITERAL");
    var ns=metadata.GetString(type.Namespace);var nameOfType=metadata.GetString(type.Name);
    output.Add(new(path,sha,(ns.Length==0?"":ns+".")+nameOfType,interfaces,kind,actor,verb,kind is null?null:kind+"."+actor+"."+verb+".>"));
   }
  }
  return output;
 }
 static IEnumerable<string> AllInterfaces(MetadataReader reader,TypeDefinition type)
 {
  foreach(var i in type.GetInterfaceImplementations())yield return InterfaceName(reader,reader.GetInterfaceImplementation(i).Interface);
  if(type.BaseType.Kind==HandleKind.TypeDefinition)foreach(var i in AllInterfaces(reader,reader.GetTypeDefinition((TypeDefinitionHandle)type.BaseType)))yield return i;
 }
 static string InterfaceName(MetadataReader metadata,EntityHandle handle)
 {
  if(handle.Kind==HandleKind.TypeReference)return metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)handle).Name);
  if(handle.Kind==HandleKind.TypeDefinition)return metadata.GetString(metadata.GetTypeDefinition((TypeDefinitionHandle)handle).Name);
  if(handle.Kind==HandleKind.TypeSpecification)
  {
   var blob=metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
   if(blob.ReadByte()!=0x15)return "UnsupportedTypeSpecification";var marker=blob.ReadByte();if(marker is not(0x11 or 0x12))return "UnsupportedGenericType";
   var coded=blob.ReadCompressedInteger();return (coded&3) switch{0=>InterfaceName(metadata,MetadataTokens.TypeDefinitionHandle(coded>>2)),1=>InterfaceName(metadata,MetadataTokens.TypeReferenceHandle(coded>>2)),_=>"UnsupportedGenericOwner"};
  }
  return "UnsupportedInterfaceHandle";
 }
}
