using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace TomasAI.IFM.Application.Api.Server.Benchmarks;

/// <summary>Explicit Development-only operator recovery using the existing fenced dataset control path.</summary>
public static class LiveEsFeedRecovery
{
    public static async Task RunAsync()
    {
        await using var connections=new NatsConnectionManager();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var connection=new MarketDataHostConnection(connections,"nats://127.0.0.1:4222","development");
        var client=new MarketDataApiClient(connection,null!);
        var status=await client.GetBackendStatusAsync(timeout.Token);
        var es=status.Datasets.Single(x=>x.Role=="Futures"&&x.Dataset=="GLBX.MDP3");
        if(es.Healthy){Console.WriteLine("ES dataset already healthy; no restart requested.");return;}
        var request=new MarketDataRecoveryRequest(Guid.NewGuid(),es.Role,es.Dataset,es.WorkerInstanceId,es.GenerationId,
            status.ValueDate??throw new InvalidOperationException("Active ValueDate is absent."),"Manual dataset restart");
        Console.WriteLine(JsonSerializer.Serialize(new {state="RequestedFencedEsRecovery",request.OperationId,request.ExpectedWorkerInstanceId,request.ExpectedGenerationId}));
        var result=await client.RecoverMarketDataAsync(request,timeout.Token);
        Console.WriteLine(JsonSerializer.Serialize(result));
        if(!result.Recovered)throw new InvalidOperationException(result.Error);
    }
}
