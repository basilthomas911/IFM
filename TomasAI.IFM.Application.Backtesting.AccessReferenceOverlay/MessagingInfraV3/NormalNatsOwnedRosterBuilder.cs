using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Workloads;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

public sealed record NormalOwnedNatsContract(string Operation,string Pattern);
public sealed record NormalNatsRosterPin(string Path,long Bytes,string Sha256);
public sealed record NormalNatsProjectorName(string AssemblyPath,string TypeName,string ActorName,string ProjectorName,bool SeparateCommittedDelivery);
public sealed record NormalNatsOwnedRoster(string Schema,string Workload,string ContractScope,bool OptionsSelected,NormalOwnedNatsContract[] Contracts,NormalNatsRosterPin[] Inputs,NormalNatsProjectorName[] Projectors,string[] UnresolvedContractTypes,string[] UnresolvedProjectorTypes,string ServiceConsumerName);
/// <summary>Finite normal compiled contract universe, not a claim that every registered actor is reached by a case.</summary>
public static class NormalNatsOwnedRosterBuilder
{
 static readonly Dictionary<ushort,OpCode> Opcodes=typeof(OpCodes).GetFields(BindingFlags.Public|BindingFlags.Static).Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)!).GroupBy(v=>unchecked((ushort)v.Value)).ToDictionary(v=>v.Key,v=>v.First());
 public static NormalNatsOwnedRoster Build(IReadOnlyList<string> selectedAssemblies,string serviceConsumerName)
 {
  if(serviceConsumerName is null||serviceConsumerName.Length>120||serviceConsumerName.Any(c=>char.IsWhiteSpace(c)||char.IsControl(c)||c is '.' or '*' or '>'))throw new InvalidDataException("ACCESS.NATS.NORMAL_SERVICE_ID_REQUIRED");
  var workload=TradingWorkloadPolicy.Parse(TradingWorkloadPolicy.DailyFuturesProfile);var routes=NormalNatsContractRoster.Read(selectedAssemblies);var result=new HashSet<NormalOwnedNatsContract>();
  void Add(string op,string pattern){if(pattern==">"||pattern.StartsWith("*",StringComparison.Ordinal))throw new InvalidDataException("ACCESS.NATS.UNBOUNDED_ROOT");result.Add(new(op,pattern));}
  foreach(var r in routes.Where(r=>r.ActorType is not null))
  {
   // These aliases are the actual normal generic producer contracts: ICommand can use RequestFunction;
   // IEvent payloads can use Notify/Realtime Core delivery and Event JetStream delivery.
   Add(r.ActorType switch{"Command"=>"command-actor","Event"=>"event-actor",_=>"actor"},r.ActorType+"."+r.Actor+"."+r.Verb+".>");
  }
  foreach(var actorType in new[]{"Command","Query","Notify","Realtime","Function","Event"})Add("subscribe",actorType+".>");
  var projectors=new List<NormalNatsProjectorName>();var unresolvedProjectors=new List<string>();
  var knownVerbs=routes.Select(r=>r.Verb).ToHashSet(StringComparer.Ordinal);
  foreach(var path in selectedAssemblies)
  {
   using var file=File.OpenRead(path);using var pe=new PEReader(file);var reader=pe.GetMetadataReader();
   foreach(var typeHandle in reader.TypeDefinitions)
   {
    var type=reader.GetTypeDefinition(typeHandle);var name=reader.GetString(type.Name);var full=reader.GetString(type.Namespace)+"."+name;
    var literalFields=type.GetFields().Select(h=>reader.GetFieldDefinition(h)).Where(f=>!f.GetDefaultValue().IsNil).Select(f=>(Name:reader.GetString(f.Name),Constant:reader.GetConstant(f.GetDefaultValue()))).Where(v=>v.Constant.TypeCode==ConstantTypeCode.String).ToDictionary(v=>v.Name,v=>System.Text.Encoding.Unicode.GetString(reader.GetBlobBytes(v.Constant.Value)),StringComparer.Ordinal);
    if(literalFields.TryGetValue("ActorName",out var actorName))
    {
     foreach(var methodHandle in type.GetMethods())
     {
      var method=reader.GetMethodDefinition(methodHandle);if(reader.GetString(method.Name)!=".cctor"||method.RelativeVirtualAddress==0)continue;
      foreach(var verb in Strings(pe,reader,method).Where(knownVerbs.Contains))Add("event-actor","Event."+actorName+"."+verb+".>");
     }
    }
    var baseName=OwnerName(reader,type.BaseType);
    var inheritedName=baseName is "ConventionalEventProjector`1" or "DatabaseOperationEventProjector`1";
    var concrete=(type.Attributes&TypeAttributes.Abstract)==0;
    var getters=type.GetMethods().Select(h=>reader.GetMethodDefinition(h)).Where(m=>reader.GetString(m.Name)=="get_ProjectorName").ToArray();if(!concrete)continue;
    if(getters.Length==0){if(inheritedName){projectors.Add(new(path,full,actorName??name,name,false));Queue(name);}continue;}
    var getter=getters[0];
    if(getter.RelativeVirtualAddress==0)continue;var projector=LiteralGetter(pe,reader,getter);
    var actorGetters=type.GetMethods().Select(h=>reader.GetMethodDefinition(h)).Where(m=>reader.GetString(m.Name)=="get_ActorName").ToArray();var projectorActor=actorGetters.Length==0||actorGetters[0].RelativeVirtualAddress==0?actorName:LiteralGetter(pe,reader,actorGetters[0]);
    if(projector is null){if(baseName.Contains("Projector",StringComparison.Ordinal))unresolvedProjectors.Add(full);continue;}
    var separate=type.GetMethods().Select(h=>reader.GetMethodDefinition(h)).Any(m=>reader.GetString(m.Name)=="get_SeparateCommittedDelivery"&&m.RelativeVirtualAddress!=0&&Instructions(pe,m).Any(i=>i.Op.Value==OpCodes.Ldc_I4_1.Value));
    projectors.Add(new(path,full,projectorActor??name,projector,separate));Queue(projector);if(separate)Queue(projector+"_Committed");
   }
  }
  void Queue(string name)
  {
   // Invoke the unchanged normal owner, rather than reimplementing its sanitisation or resource naming.
   var owner=typeof(TomasAI.IFM.Framework.Messaging.Nats.NatsJSDurableReplayQueue);
   var method=owner.GetMethod("CreateSettings",BindingFlags.NonPublic|BindingFlags.Static)??throw new MissingMethodException("Normal queue naming owner required");
   var settings=(TomasAI.IFM.Framework.Messaging.Nats.NatsJSDurableQueueSettings)method.Invoke(null,[name,TimeSpan.FromSeconds(1),3])!;
   foreach(var tuple in new[]{(settings.Names.ProcessStream,settings.Names.ProcessSubject,settings.Names.ProcessConsumer),(settings.Names.ReplayStream,settings.Names.ReplaySubject,settings.Names.ReplayConsumer)})
   {foreach(var op in new[]{"queue-subject"})Add(op,tuple.Item2);foreach(var op in new[]{"stream"})Add(op,tuple.Item1);foreach(var op in new[]{"consumer"})Add(op,tuple.Item1+"."+tuple.Item3);}
  }
  var fanout=NormalNatsCompiledResourceNames.ActorFanout(ActorType.Event,serviceConsumerName,"","","");
  Add("stream-subject",fanout.Subject);Add("subscribe",fanout.Filter);
  foreach(var op in new[]{"stream"})Add(op,fanout.Stream);
  foreach(var op in new[]{"consumer"})Add(op,fanout.Stream+"."+fanout.Consumer);
  Add("stream-list","account");
  foreach(var value in new[]{"PING","PONG","UNSUB"})Add("maintenance",value);
  var pins=selectedAssemblies.Append(typeof(NormalNatsOwnedRosterBuilder).Assembly.Location).Distinct().Order(StringComparer.Ordinal).Select(p=>{using var stream=File.OpenRead(p);return new NormalNatsRosterPin(p,stream.Length,Convert.ToHexStringLower(SHA256.HashData(stream)));}).ToArray();
  return new("IFM.NormalCompiledNatsRoster.v1",workload.Profile,"KnownNormalRegisteredContracts_ConditionalActorsNotUsageCounts",workload.IncludesOptions,result.OrderBy(v=>v.Operation,StringComparer.Ordinal).ThenBy(v=>v.Pattern,StringComparer.Ordinal).ToArray(),pins,projectors.ToArray(),routes.Where(r=>r.ActorType is null).Select(r=>r.TypeName).ToArray(),unresolvedProjectors.ToArray(),serviceConsumerName);
 }
 static string OwnerName(MetadataReader reader,EntityHandle h)
 {
  if(h.IsNil)return "";
  if(h.Kind==HandleKind.TypeDefinition)return reader.GetString(reader.GetTypeDefinition((TypeDefinitionHandle)h).Name);
  if(h.Kind==HandleKind.TypeReference)return reader.GetString(reader.GetTypeReference((TypeReferenceHandle)h).Name);
  if(h.Kind==HandleKind.TypeSpecification){var b=reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)h).Signature);if(b.ReadByte()!=0x15)return "";b.ReadByte();var n=b.ReadCompressedInteger();return (n&3) switch{0=>OwnerName(reader,MetadataTokens.TypeDefinitionHandle(n>>2)),1=>OwnerName(reader,MetadataTokens.TypeReferenceHandle(n>>2)),_=>""};}return "";
 }
 static string? LiteralGetter(PEReader pe,MetadataReader reader,MethodDefinition method)
 {
  var code=Instructions(pe,method).ToArray();if(code.Any(i=>i.Op!=OpCodes.Ldstr&&i.Op!=OpCodes.Ret&&i.Op!=OpCodes.Nop&&i.Op!=OpCodes.Stloc_0&&i.Op!=OpCodes.Ldloc_0&&i.Op!=OpCodes.Br_S))return null;
  var values=Strings(pe,reader,method).ToArray();return values.Length==1?values[0]:null;
 }
 static IEnumerable<string> Strings(PEReader pe,MetadataReader reader,MethodDefinition method)
 {foreach(var item in Instructions(pe,method))if(item.Op==OpCodes.Ldstr)yield return reader.GetUserString(MetadataTokens.UserStringHandle(item.Operand&0xFFFFFF));}
 static IEnumerable<(OpCode Op,int Operand)> Instructions(PEReader pe,MethodDefinition method)
 {
  if(method.RelativeVirtualAddress==0)yield break;var bytes=pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!;var offset=0;
  while(offset<bytes.Length){ushort code=bytes[offset++];if(code==0xFE)code=(ushort)(0xFE00|bytes[offset++]);if(!Opcodes.TryGetValue(code,out var op))throw new InvalidDataException("ACCESS.NATS.ROSTER_UNKNOWN_IL");var size=op.OperandType switch{OperandType.InlineNone=>0,OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar=>1,OperandType.InlineVar=>2,OperandType.InlineI8 or OperandType.InlineR=>8,OperandType.InlineSwitch=>checked(4+4*BitConverter.ToInt32(bytes,offset)),_=>4};var operand=size>=4?BitConverter.ToInt32(bytes,offset):0;offset=checked(offset+size);if(offset>bytes.Length)throw new InvalidDataException("ACCESS.NATS.ROSTER_INVALID_IL");yield return(op,operand);}
 }
}
public sealed record NormalNatsFanoutNames(string Stream,string Consumer,string Subject,string Filter);
public static class NormalNatsCompiledResourceNames
{
 public static NormalNatsFanoutNames ActorFanout(ActorType actorType,string consumerName,string configuredStream,string configuredDurable,string configuredFilter)
 {
  var kind=actorType.ToStringFast();var stream=string.IsNullOrWhiteSpace(configuredStream)?kind+"Stream":configuredStream;var durable=configuredDurable;
  if(!string.IsNullOrWhiteSpace(consumerName))durable=kind+"Consumer-"+consumerName;else if(string.IsNullOrWhiteSpace(durable))durable=kind+"Consumer";
  var subject=kind+".>";return new(stream,durable,subject,string.IsNullOrWhiteSpace(configuredFilter)?subject:configuredFilter);
 }
}
