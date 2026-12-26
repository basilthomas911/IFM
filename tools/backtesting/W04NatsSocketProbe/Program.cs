using NATS.Client.JetStream;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NATS.Client.Core;
using NATS.Net;
using NATS.Client.JetStream.Models;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
if(args.Length==4&&args[0]=="build-roster")
{
 var selected=Directory.GetFiles(Path.GetFullPath(args[1]),"TomasAI.IFM.*.dll");var roster=NormalNatsOwnedRosterBuilder.Build(selected,args[3]=="--normal-default"?"":args[3]);var target=Path.GetFullPath(args[2]);if(File.Exists(target))throw new IOException("New roster evidence required");await File.WriteAllTextAsync(target,JsonSerializer.Serialize(roster,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(new{Contracts=roster.Contracts.Length,Projectors=roster.Projectors.Length,Unknown=roster.UnresolvedContractTypes.Length,UnresolvedProjectors=roster.UnresolvedProjectorTypes.Length}));return 0;
}
if(args.Length==3&&args[0]=="roster")
{
 var files=Directory.GetFiles(Path.GetFullPath(args[1]),"TomasAI.IFM.*.dll");var routes=NormalNatsContractRoster.Read(files);var target=Path.GetFullPath(args[2]);if(File.Exists(target))throw new IOException("New roster rosterEvidence required");
 var rosterEvidence=new{Scope="CompiledMetadataOnly_NoApplicationOrDI",AssemblyCount=files.Length,Rows=routes,RouteCount=routes.Count,SubjectPatterns=routes.Where(r=>r.SubjectPattern is not null).Select(r=>r.SubjectPattern).Distinct().Order().ToArray(),UnknownActorTypeRows=routes.Count(r=>r.ActorType is null),SourceSelectionRequired=true};
 await File.WriteAllTextAsync(target,JsonSerializer.Serialize(rosterEvidence,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(new{rosterEvidence.AssemblyCount,rosterEvidence.RouteCount,rosterEvidence.UnknownActorTypeRows,DistinctPatterns=rosterEvidence.SubjectPatterns.Length}));return 0;
}
if(args.Length is not(2 or 3))throw new ArgumentException("<new private fixture root> <new evidence path>");
var scenario=args.Length==3?args[2]:"positive";
var root=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);
if(Directory.Exists(root)||File.Exists(output))throw new IOException("New isolated fixture and evidence required");
CaseOwnedResourceBackend.EnsurePrivateDirectory(root);Directory.CreateDirectory(Path.Combine(root,"runtime-temp"));
var repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
var exe=Path.Combine(repo,".artifacts/blocker-resolution/tools/nats-2.11.0/nats-server-v2.11.0-windows-amd64/nats-server.exe");
var helper=Path.Combine(repo,"tools/backtesting/CaseResource.ConsoleSignal/bin/Debug/net11.0/CaseResource.ConsoleSignal.exe");
var principal="w04_socket_fixture";var account="W04_SOCKET";var password=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));var inbox="_INBOX.IFM_W04_SOCKET";var sysPassword=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
var config=Path.Combine(root,"nats.conf");await File.WriteAllTextAsync(config,"host:127.0.0.1\nport:14222\nsystem_account:W04_SYS\nlogfile:"+JsonSerializer.Serialize(Path.Combine(root,"nats.log"))+"\njetstream {store_dir:"+JsonSerializer.Serialize(Path.Combine(root,"jetstream"))+"}\naccounts { "+account+" {jetstream:enabled;users:[{user:"+JsonSerializer.Serialize(principal)+",password:"+JsonSerializer.Serialize(password)+"}]}, W04_SYS {users:[{user:w04_socket_sys,password:"+JsonSerializer.Serialize(sysPassword)+"}]} }\n");
var native=typeof(CaseOwnedResourceBackend).Assembly.GetType("TomasAI.IFM.Application.Backtesting.CaseResources.OwnedHiddenNatsConsole")!;
using var process=(Process)native.GetMethod("Start",BindingFlags.Public|BindingFlags.Static)!.Invoke(null,[exe,config,root])!;
var ticks=process.StartTime.ToUniversalTime().Ticks;var exeHash=Hash(await File.ReadAllBytesAsync(exe));var checks=new List<string>();CaseAccessSession? access=null;bool graceful=false;string? code=null;bool passed=false;
try{
 using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(25));var ct=deadline.Token;string? info=null;
 for(var i=0;i<100;i++){try{using var tcp=new TcpClient();await tcp.ConnectAsync(IPAddress.Loopback,14222,ct);using var reader=new StreamReader(tcp.GetStream());info=await reader.ReadLineAsync(ct);break;}catch(SocketException){await Task.Delay(50,ct);}}
 if(info is null||!info.StartsWith("INFO "))throw new InvalidDataException("INFO missing");using var server=JsonDocument.Parse(info[5..]);var id=server.RootElement.GetProperty("server_id").GetString()!;
 var route="nats://127.0.0.1:14222/"+principal;var hash=new string('a',64);
 var rules=new List<CaseAccessRule>();foreach(var mode in new[]{"connect","read","write"})rules.Add(new("nats-socket",mode,route));rules.Add(new("nats-application","connect",route));foreach(var mode in new[]{"publish","write","subscribe"})rules.Add(new("nats-wire",mode,route));
 var topics=new List<CaseAccessNatsRule>();void Rule(string op,string name)=>topics.Add(new(route,op,name));
 foreach(var op in new[]{"publish","request","subscribe","deliver","stream-subject"})Rule(op,"Command.Fixture.Submit.>");foreach(var op in new[]{"subscribe","deliver","reply","publish"})Rule(op,inbox+".>");
 foreach(var op in new[]{"stream-write","stream-read","consumer-list"})Rule(op,"W04_CANARY");foreach(var op in new[]{"consumer-write","consumer-read","consume","ack"})Rule(op,"W04_CANARY.canary");foreach(var name in new[]{"PING","PONG","UNSUB"})Rule("maintenance",name);
 access=new(new(1,new(Guid.NewGuid(),1,1,hash,hash),rules.ToArray(),MaximumReceipts:4096,MaximumCounters:4096,NatsRules:topics.ToArray()),()=>{});NormalEffectAccess.Install(access);NatsAuditSocketProfile.Configure(id,principal,account,inbox);
 await using var manager=new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username=principal,Password=password});var client=await manager.GetClientAsync("nats://127.0.0.1:14222",ct);
 await using var observer=new NatsClient(new NatsOpts{Url="nats://127.0.0.1:14222",AuthOpts=new NatsAuthOpts{Username=principal,Password=password},Name="W04FixtureObserver_NotApplication",DrainSubscriptionsOnDispose=false});await observer.ConnectAsync();await using var observerSub=await observer.Connection.SubscribeCoreAsync<byte[]>("Command.Forbidden.>",cancellationToken:ct);await observer.PingAsync(ct);
 checks.Add("ActualSdkConnectionAndServerIdentity");
 var js=await manager.GetJetStreamContextAsync("nats://127.0.0.1:14222",ct);await js.CreateOrUpdateStreamAsync(new StreamConfig("W04_CANARY",["Command.Fixture.Submit.>"]){Storage=StreamConfigStorage.File},ct);checks.Add("ActualJetStreamOwnedStream");
 var consumer=await js.CreateOrUpdateConsumerAsync("W04_CANARY",new ConsumerConfig("canary"){AckPolicy=ConsumerConfigAckPolicy.Explicit,FilterSubject="Command.Fixture.Submit.>"},ct);
 var bytes=Encoding.UTF8.GetBytes("binary-canary\r\nPUB Command.Forbidden.fake 5\r\n"+new string('x',65536));var serializer=new NatsByteArrayMessageSerializer();var ack=await js.PublishAsync("Command.Fixture.Submit.1",bytes,serializer:serializer,cancellationToken:ct);ack.EnsureSuccess();checks.Add("DurableBrokerAcknowledgementWithBinaryPayloadSkip");
 await foreach(var message in consumer.ConsumeAsync<byte[]>(serializer:serializer,cancellationToken:ct)){if(message.Data is null||!message.Data.SequenceEqual(bytes))throw new InvalidDataException("Payload changed");await message.AckAsync(cancellationToken:ct);checks.Add("ActualConsumerPayloadUnchangedAndAcknowledged");break;}
 var factory=new NatsAuditedSocketFactory(new(id,principal,account,inbox));
 async Task SendAll(INatsSocketConnection channel,string text){var data=Encoding.UTF8.GetBytes(text);for(var pos=0;pos<data.Length;){var n=await channel.SendAsync(data.AsMemory(pos));if(n<=0)throw new IOException("Short socket write");pos+=n;}}
 async Task Authenticate(INatsSocketConnection channel){await channel.ReceiveAsync(new byte[65536]);await SendAll(channel,"CONNECT "+JsonSerializer.Serialize(new{user=principal,pass=password,verbose=false})+"\r\n");}
 if(scenario=="positive")
 {
  await using(var fragmented=await factory.ConnectAsync(new Uri("nats://127.0.0.1:14222"),new NatsOpts{AuthOpts=new NatsAuthOpts{Username=principal}},ct)){await Authenticate(fragmented);await SendAll(fragmented,"PUB Command.Fixture.Submit.2 3\r");await SendAll(fragmented,"\nabc\r\n");}checks.Add("ActualPartialHeaderAndReturnedByteCountsPreserved");
  var connectionsBefore=access.Snapshot().Counters.Where(c=>c.Capability=="nats-socket"&&c.Mode=="connect").Sum(c=>c.Observed);
  await using(var system=new NatsClient(new NatsOpts{Url="nats://127.0.0.1:14222",AuthOpts=new NatsAuthOpts{Username="w04_socket_sys",Password=sysPassword},DrainSubscriptionsOnDispose=false}))
  {await system.ConnectAsync();var payload=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{cid=client.Connection.ServerInfo.ClientId}));var reply=await system.RequestAsync<byte[],byte[]>("$SYS.REQ.SERVER."+id+".KICK",payload,requestSerializer:serializer,replySerializer:serializer,cancellationToken:ct);if(reply.Data is null)throw new InvalidDataException("Missing authorised kick response");}
  for(var i=0;i<150&&access.Snapshot().Counters.Where(c=>c.Capability=="nats-socket"&&c.Mode=="connect").Sum(c=>c.Observed)<=connectionsBefore;i++)await Task.Delay(50,ct);
  await client.PingAsync(ct);if(access.Snapshot().Counters.Where(c=>c.Capability=="nats-socket"&&c.Mode=="connect").Sum(c=>c.Observed)<=connectionsBefore)throw new InvalidDataException("SDK reconnect not observed");checks.Add("ActualSdkReconnectAfterAuthorisedServerKickUsesPinnedFactory");
  if(access.Snapshot().Faulted)throw new InvalidDataException("Expected owned lifecycle incorrectly latched failure");checks.Add("PositiveSdkLifecycleHasNoGuardFault");passed=true;
 }
 else
 {
  if(scenario=="negative-info")
  {var wrongFactory=new NatsAuditedSocketFactory(new("WRONG_SERVER_ID",principal,account,inbox));await using var wrong=await wrongFactory.ConnectAsync(new Uri("nats://127.0.0.1:14222"),new NatsOpts{AuthOpts=new NatsAuthOpts{Username=principal}},ct);try{await wrong.ReceiveAsync(new byte[65536]);throw new InvalidDataException("Foreign server ID accepted");}catch(CaseAccessException e)when(e.Code=="ACCESS.NATS.SERVER_IDENTITY"){checks.Add("ActualInfoServerMismatchRejectedBeforeCredentials");}}
  else if(scenario=="negative-endpoint")
  {try{await factory.ConnectAsync(new Uri("nats://127.0.0.1:14223"),new NatsOpts{AuthOpts=new NatsAuthOpts{Username=principal}},ct);throw new InvalidDataException("Foreign endpoint accepted");}catch(CaseAccessException e)when(e.Code=="ACCESS.NATS.SOCKET_DESTINATION"){checks.Add("ForeignReconnectEndpointRejectedBeforeTcp");}}
  else if(scenario=="negative-fragment")
  {await using var forbidden=await factory.ConnectAsync(new Uri("nats://127.0.0.1:14222"),new NatsOpts{AuthOpts=new NatsAuthOpts{Username=principal}},ct);await Authenticate(forbidden);await SendAll(forbidden,"PUB Command.Forbidden.Submit.2 3\r");try{await SendAll(forbidden,"\nabc\r\n");throw new InvalidDataException("Fragmented forbidden frame accepted");}catch(CaseAccessException e)when(e.Code=="ACCESS.NATS.UNDECLARED_RESOURCE"){checks.Add("FragmentedUndeclaredHeaderDeniedBeforeCompletingBrokerFrame");}}
  else if(scenario=="negative-subject")
  {try{await client.PublishAsync("Command.Forbidden.Submit.1",new byte[]{1,2,3},cancellationToken:ct);}catch{}for(var i=0;i<100&&!access.Snapshot().Faulted;i++)await Task.Delay(50,ct);checks.Add("ActualSdkForeignSubjectRejected");}
  else throw new InvalidDataException("Unknown component scenario");
  if(!access.Snapshot().Faulted)throw new InvalidDataException("Actual violation did not latch qualification failure");checks.Add("ActualViolationIrreversiblyLatchesCaseFailure");
  await observer.PingAsync(ct);if(observerSub.Msgs.TryRead(out _))throw new InvalidDataException("Forbidden complete frame reached broker observer");checks.Add("IndependentBrokerObserverReceivedNoForbiddenFrame");passed=true;
 }

}catch(Exception error){code=error is CaseAccessException a?a.Code:error is InvalidDataException?error.Message:error.GetType().Name;}
finally{
 try{if(!process.HasExited){var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in new[]{process.Id.ToString(),ticks.ToString(),exe,exeHash})start.ArgumentList.Add(arg);using var stop=Process.Start(start)!;await stop.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));graceful=stop.ExitCode==0&&process.HasExited;}}catch{}
 if(!process.HasExited){process.Kill();await process.WaitForExitAsync();}if(!graceful)passed=false;
}
Directory.CreateDirectory(Path.GetDirectoryName(output)!);var evidence=new{Status=passed?"Passed":"Failed",Code=code,Scope="ActualSdkPrivateNatsSocketComponent_NoApplication",Scenario=scenario,ExpectedFatalViolation=scenario!="positive",FixtureObserverNotApplication=true,Checks=checks,GracefulInfrastructureJoin=graceful,ProcessId=process.Id,StartedUtcTicks=ticks,ExecutableSha256=exeHash,ConfigurationSha256=Hash(await File.ReadAllBytesAsync(config)),Access=access?.Snapshot(),NormalApplicationStarted=false,FinancialLifecycleExecuted=false};await File.WriteAllTextAsync(output,JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(new{evidence.Status,evidence.Code,ChecksPassed=checks.Count,GracefulJoin=graceful,NormalApplicationStarted=false}));return passed?0:2;
static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
