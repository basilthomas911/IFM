using System.Text.Json;using System.Text.Json.Nodes;using TomasAI.IFM.Application.Backtesting.CasePreparation;using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
var bytes=File.ReadAllBytes(args[0]);var root=JsonNode.Parse(bytes)!.AsObject();var subjects=root["Contracts"]!.Deserialize<OwnedRuntimeNatsContract[]>()!;var producer=root["Inputs"]!.AsArray().Select(n=>n!.Deserialize<WorkerPinnedFile>()!).Single(p=>Path.GetFileName(p.Path)=="TomasAI.IFM.Framework.Messaging.Nats.dll"&&p.Bytes==new FileInfo(args[1]).Length);var checks=new List<string>();
void Deny(string name,Action a){try{a();throw new Exception("Expected denial: "+name);}catch(InvalidDataException){checks.Add(name);}}
OwnedRuntimeNatsRoster.Verify(bytes,producer,subjects.Reverse().ToArray());checks.Add("ExactPinnedRosterOrderIndependent");
Deny("NoArbitraryAddedContract",()=>OwnedRuntimeNatsRoster.Verify(bytes,producer,[..subjects,new("publish","Unknown.Actor.Verb.>")]));
Deny("NoMissingContract",()=>OwnedRuntimeNatsRoster.Verify(bytes,producer,subjects.Skip(1).ToArray()));
Deny("ProducerAssemblyMismatch",()=>OwnedRuntimeNatsRoster.Verify(bytes,producer with{Sha256=new string('0',64)},subjects));
var mutated=root.DeepClone().AsObject();mutated["ServiceConsumerName"]="ifm-backtest-worker";Deny("QueueGroupCannotMasqueradeAsConsumerName",()=>OwnedRuntimeNatsRoster.Verify(JsonSerializer.SerializeToUtf8Bytes(mutated),producer,subjects));
mutated=root.DeepClone().AsObject();mutated["OptionsSelected"]=true;Deny("OptionsWorkloadRejected",()=>OwnedRuntimeNatsRoster.Verify(JsonSerializer.SerializeToUtf8Bytes(mutated),producer,subjects));
mutated=root.DeepClone().AsObject();mutated["UnresolvedContractTypes"]!.AsArray().Add("Unknown");Deny("UnresolvedOwnerRejected",()=>OwnedRuntimeNatsRoster.Verify(JsonSerializer.SerializeToUtf8Bytes(mutated),producer,subjects));
var proof=new{Status="Passed",Scope="PinnedCompiledRosterHostComponent_NoApplication",NormalApplicationStarted=false,FinancialLifecycleExecuted=false,Checks=checks};File.WriteAllText(args[2],JsonSerializer.Serialize(proof,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(proof));
