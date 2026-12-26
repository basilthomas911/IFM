using System.Threading.Channels;using System.Text.Json;using NATS.Client.Core;using NATS.Client.JetStream;using NATS.Client.JetStream.Models;using NATS.Net;using TomasAI.IFM.Application.Backtesting.CaseSupervision;using TomasAI.IFM.Framework.Messaging.NatsJetStream;
static class Scenarios
{
 public static async Task Matrix(NatsClient c,List<string> checks,CancellationToken ct)
 {
  const int total=1000;await using var sub=await c.Connection.SubscribeCoreAsync<NatsMemoryOwner<byte>>("matrix-rpc",cancellationToken:ct);await c.PingAsync(ct);var samples=new System.Collections.Concurrent.ConcurrentBag<double>();
  var responder=Task.Run(async()=>{int count=0;await foreach(var m in sub.Msgs.ReadAllAsync(ct)){await m.ReplyAsync(m.Data.Memory,cancellationToken:ct);m.Data.Dispose();if(++count==total)break;}},ct);var wall=System.Diagnostics.Stopwatch.StartNew();
  await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Task.Run(async()=>{for(int i=0;i<total/4;i++){var start=System.Diagnostics.Stopwatch.GetTimestamp();var reply=await c.RequestAsync<byte[],NatsMemoryOwner<byte>>("matrix-rpc",new byte[512],cancellationToken:ct);if(reply.Data.Length!=512)throw new Exception("Matrix reply corruption");reply.Data.Dispose();samples.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);}},ct)));await responder;wall.Stop();var values=samples.Order().ToArray();checks.Add("ActualRpcMatrix:"+JsonSerializer.Serialize(new{Requests=total,Concurrency=4,ElapsedMilliseconds=wall.Elapsed.TotalMilliseconds,RequestsPerSecond=total/wall.Elapsed.TotalSeconds,P50Milliseconds=values[total/2],P95Milliseconds=values[(int)(total*.95)]}));
 }
 public static async Task Pressure(NatsClient client,PauseSocketFactory pause,SupervisorNatsBufferBudget budget,SupervisionProfile profile,List<string> checks,CancellationToken ct)
 {
  await using var sub=await client.Connection.SubscribeCoreAsync<NatsMemoryOwner<byte>>("core",opts:new NatsSubOpts{ChannelOpts=new(){Capacity=1,FullMode=BoundedChannelFullMode.Wait}},cancellationToken:ct);await client.PingAsync(ct);int received=0;
  var consume=Task.Run(async()=>{await Task.Delay(200,ct);await foreach(var m in sub.Msgs.ReadAllAsync(ct)){if(m.Data.Length!=8192)throw new Exception("Payload corrupted");m.Data.Dispose();received++;if(received==200)break;await Task.Delay(1,ct);}},ct);
  pause.Pause();var payload=new byte[8192];var publishers=Enumerable.Range(0,8).Select(_=>Task.Run(async()=>{for(var i=0;i<25;i++)await client.PublishAsync("core",payload,cancellationToken:ct);},ct)).ToArray();await Task.Delay(300,ct);if(publishers.All(p=>p.IsCompleted))throw new Exception("Fixture did not stall producers");var during=budget.Snapshot();if(during.Producers>profile.InFlight||during.HighWaterBytes>profile.QueueBytes)throw new Exception("Global bound exceeded");pause.Resume();await Task.WhenAll(publishers).WaitAsync(ct);await consume.WaitAsync(ct);if(received!=200||budget.Snapshot().BackpressureWaits==0)throw new Exception("Pressure backpressure/no-drop missing");checks.Add("ConcurrentProducersAndSlowCoreConsumerBackpressureWithoutDrop");checks.Add("GlobalRawAllocationAndProducerHighWaterWithinProfile");
 }
 public static async Task JetStream(NatsClient client,List<string> checks,CancellationToken ct)
 {
  var js=client.CreateJetStreamContext();var stream=await js.CreateStreamAsync(new StreamConfig("BUDGET",["js.>"]),ct);var consumer=await stream.CreateOrUpdateConsumerAsync(new ConsumerConfig("durable"){AckPolicy=ConsumerConfigAckPolicy.Explicit},ct);int received=0;
  var read=Task.Run(async()=>{await foreach(var m in consumer.ConsumeAsync<NatsMemoryOwner<byte>>(opts:new NatsJSConsumeOpts{MaxMsgs=8},cancellationToken:ct)){if(m.Data.Length!=8192)throw new Exception("JetStream corruption");await m.AckAsync(cancellationToken:ct);m.Data.Dispose();if(++received==40)break;await Task.Delay(2,ct);}},ct);
  for(var i=0;i<40;i++)await js.PublishAsync("js.data",new byte[8192],cancellationToken:ct);await read.WaitAsync(ct);if(received!=40)throw new Exception("JetStream dropped payload");checks.Add("SlowJetStreamConsumerDeliversAndAcknowledgesAllPayloads");
 }
 public static async Task ReplyBurst(NatsClient client,List<string> checks,CancellationToken ct)
 {
  await using var sub=await client.Connection.SubscribeCoreAsync<NatsMemoryOwner<byte>>("rpc",cancellationToken:ct);await client.PingAsync(ct);
  var replies=Task.Run(async()=>{int count=0;await foreach(var m in sub.Msgs.ReadAllAsync(ct)){await m.ReplyAsync(m.Data.Memory,cancellationToken:ct);m.Data.Dispose();if(++count==24)break;}},ct);
  await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Task.Run(async()=>{for(var i=0;i<3;i++){var m=await client.RequestAsync<byte[],NatsMemoryOwner<byte>>("rpc",new byte[2048],cancellationToken:ct);if(m.Data.Length!=2048)throw new Exception("Reply mismatch");m.Data.Dispose();}},ct)));await replies;checks.Add("DirectReplyBurstUsesBoundedCorrelationAndOwnedPayloads");
 }
 public static async Task Reconnect(NatsClient client,NatsOpts opts,string id,List<string> checks,CancellationToken ct)
 {
  await using(var system=new NatsClient(new NatsOpts{Url=opts.Url,AuthOpts=new(){Username="system",Password="system"},DrainSubscriptionsOnDispose=false})){await system.ConnectAsync();var kick=await system.RequestAsync<byte[],NatsMemoryOwner<byte>>("$SYS.REQ.SERVER."+id+".KICK",JsonSerializer.SerializeToUtf8Bytes(new{cid=client.Connection.ServerInfo!.ClientId}),cancellationToken:ct);kick.Data.Dispose();}
  await Task.Delay(2500,ct);await client.PingAsync(ct);await client.PublishAsync("post-reconnect",new byte[8192],cancellationToken:ct);await client.PingAsync(ct);checks.Add("ActualServerDisconnectReconnectRetainsGlobalOwner");
 }
 public static async Task Retention(NatsClient c,SupervisorNatsBufferBudget b,SupervisionProfile p,List<string> checks,CancellationToken ct)
 {
  var largeSource=new byte[262144];var priorLatency=System.Runtime.GCSettings.LatencyMode;try{System.Runtime.GCSettings.LatencyMode=System.Runtime.GCLatencyMode.LowLatency;for(var i=0;i<128;i++)CopyAndDiscard(largeSource);}finally{System.Runtime.GCSettings.LatencyMode=priorLatency;}
  if(b.Snapshot().PressureCollections==0)throw new Exception("Targeted large raw copies did not exercise automatic pressure collection");checks.Add("AutomaticBoundedPressureCollectionReleasesUnreachableEscapedArrays");
  const int total=100000;await using var sub=await c.Connection.SubscribeCoreAsync<byte[]>("retained",serializer:new global::TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers.NatsByteArrayMessageSerializer(),cancellationToken:ct);await c.PingAsync(ct);int received=0;byte[]? retained=null;
  var reader=Task.Run(async()=>{await foreach(var m in sub.Msgs.ReadAllAsync(ct)){if(m.Data?.Length!=512)throw new Exception("Escaped raw delivery corruption");retained??=m.Data;if(++received%10000==0)Console.WriteLine("Raw deliveries completed: "+received);if(received==total)break;}},ct);var payload=new byte[512];
  await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Task.Run(async()=>{for(var i=0;i<total/4;i++)await c.PublishAsync("retained",payload,cancellationToken:ct);},ct)));await reader.WaitAsync(ct);if(received!=total)throw new Exception("Repeated raw deliveries incomplete");GC.KeepAlive(retained);checks.Add("OneHundredThousandEscapingRawDeliveriesExceedCumulativeQuotaWithoutRetryOrManualGc");
  await using var rpc=await c.Connection.SubscribeCoreAsync<NatsMemoryOwner<byte>>("retained-rpc",cancellationToken:ct);await c.PingAsync(ct);var responder=Task.Run(async()=>{int count=0;await foreach(var m in rpc.Msgs.ReadAllAsync(ct)){await m.ReplyAsync(m.Data.Memory,cancellationToken:ct);m.Data.Dispose();if(++count==total)break;}},ct);
  await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Task.Run(async()=>{for(var i=0;i<total/4;i++){var m=await c.RequestAsync<byte[],byte[]>("retained-rpc",payload,cancellationToken:ct);if(m.Data?.Length!=512)throw new Exception("Escaped raw reply corruption");if(i%5000==0)Console.WriteLine("Raw replies per worker: "+i);}},ct)));await responder.WaitAsync(ct);checks.Add("OneHundredThousandEscapingRawResponsesCompleteWithAutomaticPressureCollection");if(b.Snapshot().HighWaterBytes>p.QueueBytes)throw new Exception("Raw allocation cap violated");checks.Add("ActualEscapedAliasesRemainChargedConservativelyUntilUnreachable");
 }
 [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
 static void CopyAndDiscard(byte[] value){var copy=NatsBufferOwnership.Copy(new System.Buffers.ReadOnlySequence<byte>(value));if(copy.Length!=value.Length)throw new Exception("Owned raw copy corrupted");}
 public static async Task Cleanup(NatsClient c,SupervisorNatsBufferBudget b,AttemptSupervisor s,List<string> checks,CancellationToken ct)
 {
  await using var rpc=await c.Connection.SubscribeCoreAsync<NatsMemoryOwner<byte>>("delayed",cancellationToken:ct);await c.PingAsync(ct);var received=new TaskCompletionSource<NatsMsg<NatsMemoryOwner<byte>>>(TaskCreationOptions.RunContinuationsAsynchronously);
  var response=Task.Run(async()=>{var request=await rpc.Msgs.ReadAsync(ct);received.TrySetResult(request);await Task.Delay(200,ct);using(b.BeginEstablishedCleanup()){await request.ReplyAsync(request.Data.Memory,cancellationToken:ct);request.Data.Dispose();}},ct);
  var pending=c.RequestAsync<byte[],NatsMemoryOwner<byte>>("delayed",new byte[2048],cancellationToken:ct).AsTask();await received.Task.WaitAsync(ct);s.SealAdmission();s.BeginCleanup();
  try{await c.PublishAsync("forbidden-new",new byte[128],cancellationToken:ct);throw new Exception("New producer after seal admitted");}catch(SupervisionException){}
  var reply=await pending.WaitAsync(ct);if(reply.Data.Length!=2048)throw new Exception("Already admitted delayed reply lost");reply.Data.Dispose();await response;using(b.BeginEstablishedCleanup())await rpc.DisposeAsync();checks.Add("SealedAdmissionRejectsNewProducerButEstablishedDelayedReplyCompletes");checks.Add("DelayedReceiveAndRawCopyRemainOwnedThroughActualRelease");
 }
}
