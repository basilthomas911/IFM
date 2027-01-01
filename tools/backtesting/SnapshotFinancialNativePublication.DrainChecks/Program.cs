using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotFinancialRecoverySource;
var checks=new List<string>();void Need(bool value,string name){if(!value)throw new Exception(name);checks.Add(name);}
void Accept(JsonObject obj,string name){using var d=JsonDocument.Parse(obj.ToJsonString());FinancialRecoveryOriginalQuote.RequireFinancialDrainedEvidence(d.RootElement);checks.Add(name);}
void Reject(JsonObject obj,string name){try{using var d=JsonDocument.Parse(obj.ToJsonString());FinancialRecoveryOriginalQuote.RequireFinancialDrainedEvidence(d.RootElement);}catch(Exception e)when(e is InvalidDataException or KeyNotFoundException or InvalidOperationException){checks.Add(name);return;}throw new Exception(name);}
var v2=JsonNode.Parse("""{"Contract":"FinancialNativeSourceFrameDrained.v2","ActualRootAndAuditDrained":true,"InputAcknowledgementObserved":false,"FinancialReadinessInferred":false}""")!.AsObject();
var v3=JsonNode.Parse("""{"Contract":"FinancialNativeSourceFrameDrained.v3","ActualFinancialFrameJoined":true,"StrategyAuditDrained":false,"StrategyAuditBoundary":"ApprovedEntry.BeforeNextGroup.FinalObservationAndStop","InputAcknowledgementObserved":false,"FinancialReadinessInferred":false}""")!.AsObject();
Accept(v2,"Existing v2 fully drained evidence remains accepted");Accept(v3,"v3 accepts financial join without claiming strategy audit durability");
void Bad(JsonObject source,string key,JsonNode? value,string name){var copy=source.DeepClone().AsObject();copy[key]=value;Reject(copy,name);}
Bad(v2,"ActualRootAndAuditDrained",false,"v2 cannot waive legacy audit requirement");
Bad(v3,"ActualFinancialFrameJoined",false,"v3 rejects unjoined financial frame");
Bad(v3,"StrategyAuditDrained",true,"v3 cannot invent independent audit drain");
Bad(v3,"ActualRootAndAuditDrained",true,"v3 rejects obsolete combined durability claim");
Bad(v3,"StrategyAuditBoundary","None","v3 cannot omit independent audit completion barriers");
Bad(v3,"InputAcknowledgementObserved",true,"Drained evidence cannot substitute for genuine native ACK");
Bad(v3,"FinancialReadinessInferred",true,"Native drain does not infer financial readiness");
Bad(v3,"Contract","FinancialNativeSourceFrameDrained.v99","Unknown evidence versions fail closed");
var missing=v3.DeepClone().AsObject();missing.Remove("ActualFinancialFrameJoined");Reject(missing,"Missing financial join fails closed");
using(var pe=new PEReader(File.OpenRead(args[0]))){var metadata=pe.GetMetadataReader();var members=metadata.MemberReferences.Select(h=>metadata.GetString(metadata.GetMemberReference(h).Name)).ToArray();Need(!members.Contains("DrainSnapshotAuditAsync"),"Actual native publication module has no independent strategy-audit drain call");Need(members.Contains("JoinBeforeNativeAcknowledgementAsync"),"Actual native publication retains financial callback and causal-message join before ACK");Need(members.Contains("DrainAndReleaseAsync"),"Actual native publication retains financial lease release after real ACK");}
File.WriteAllText(args[1],JsonSerializer.Serialize(new{Passed=true,Checks=checks.Count,Results=checks,FinancialEffects=false,ActualRecoveryAssembly=typeof(FinancialRecoveryOriginalQuote).Assembly.Location},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine("PASS "+checks.Count);
