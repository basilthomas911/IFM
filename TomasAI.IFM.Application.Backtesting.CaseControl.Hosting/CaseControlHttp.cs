using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

public static class CaseControlHttp
{
    static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web){PropertyNameCaseInsensitive=false,RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    static readonly JsonSerializerOptions Response=new(){Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    /// <summary>No public worker-completion, Advance, arbitrary command or evidence injection route is exposed.</summary>
    public static void MapCaseControlV2(this IEndpointRouteBuilder endpoints,CaseController controller,ICaseControlAuthorization access,VersionedControlStore store)
    {
        void Get(string path,Func<HttpContext,Task<IResult>> handler)=>endpoints.MapGet(path,(Delegate)handler);
        void Post(string path,Func<HttpContext,Task<IResult>> handler)=>endpoints.MapPost(path,(Delegate)handler);
        Get("/api/backtesting/v2/status",(HttpContext http)=>Execute(http,access,ControlPermission.Read,async (capability,token)=>
            Results.Json(new{Version=2,ControllerEpoch=controller.OwnerEpoch,controller.ControllerId,State=await controller.ReadStatusAsync(capability,token)},Response)));
        Post("/api/backtesting/v2/start",(HttpContext http)=>Execute(http,access,ControlPermission.Start,async (capability,token)=>
            OperationResult(await controller.StartAsync(await Read<StartControlRequest>(http,token),capability,token))));
        Post("/api/backtesting/v2/stop",(HttpContext http)=>Execute(http,access,ControlPermission.Stop,async (capability,token)=>
            Results.Json(await controller.StopAsync(await Read<MutateControlRequest>(http,token),capability,token),Response)));
        Post("/api/backtesting/v2/reset",(HttpContext http)=>Execute(http,access,ControlPermission.Reset,async (capability,token)=>
            Results.Json(await controller.ResetAsync(await Read<MutateControlRequest>(http,token),capability,token),Response)));
        Post("/api/backtesting/v2/recover",(HttpContext http)=>Execute(http,access,ControlPermission.Recover,async (capability,token)=>
            Results.Json(await controller.RecoverAsync(await Read<MutateControlRequest>(http,token),capability,token),Response)));
        // Old Start inputs can resolve old immutable receipts, never execute as a new version-two run.
        Post("/api/backtesting/start",(HttpContext http)=>Execute(http,access,ControlPermission.Start,async (_,token)=>
        {
            var bytes=await ReadBytes(http,token);var input=FrozenLegacyControlDecoder.ReadLegacyStartFingerprint(bytes);
            var prior=store.FindOperation(input.OperationId,"IFM.Backtesting.Input.v1",input.RequestSha256);
            return prior is null?Error(426,"CONTROL.CLIENT.V2_REQUIRED"):Results.Content(prior.ReplyJson,"application/json");
        }));
    }
    public static async Task<IResult> Execute(HttpContext http,ICaseControlAuthorization access,ControlPermission permission,Func<string,CancellationToken,Task<IResult>> body)
    {
        try
        {
            var address=http.Connection.RemoteIpAddress;
            if(address is null||!IPAddress.IsLoopback(address.IsIPv4MappedToIPv6?address.MapToIPv4():address))return Error(401,"CONTROL.LOOPBACK_REQUIRED");
            var header=http.Request.Headers.Authorization;
            if(header.Count!=1||header[0] is not {Length:71} text||!text.StartsWith("Bearer ",StringComparison.Ordinal))return Error(401,"CONTROL.UNAUTHORIZED");
            var capability=text[7..];await access.AuthorizeAsync(capability,permission,http.RequestAborted);
            return await body(capability,http.RequestAborted);
        }
        catch(CaseControlException failure){return Error(failure.Status,failure.Code);}
        catch(ControlStoreException failure)
        {
            var conflict=failure.Code.Contains("CONFLICT",StringComparison.Ordinal)||failure.Code.Contains("STALE",StringComparison.Ordinal)||failure.Code.Contains("FENCED",StringComparison.Ordinal);
            return Error(failure.Code.StartsWith("CONTROL.LEGACY.START_INPUT",StringComparison.Ordinal)?400:conflict?409:503,failure.Code);
        }
        catch(Exception failure)when(failure is JsonException or FormatException or ArgumentException or InvalidOperationException){return Error(400,"CONTROL.HTTP.INVALID_INPUT");}
        catch(OperationCanceledException){return Error(503,"CONTROL.HTTP.CANCELLED");}
        catch(IOException){return Error(503,"CONTROL.HTTP.OWNER_OR_INPUT_UNAVAILABLE");}
    }
    static IResult Error(int status,string code)=>Results.Json(new{Version=2,Code=code},Response,statusCode:status);
    static IResult OperationResult(JsonObject reply)=>Results.Json(reply,Response,statusCode:reply["Status"]?.GetValue<string>()=="Rejected"?reply["HttpStatus"]?.GetValue<int>()??503:202);
    static async Task<T> Read<T>(HttpContext http,CancellationToken token)=>JsonSerializer.Deserialize<T>(StrictControlJson.Parse(await ReadBytes(http,token)),Web)??throw new JsonException("A request is required.");
    static async Task<byte[]> ReadBytes(HttpContext http,CancellationToken token)
    {
        if(http.Request.ContentLength>65536)throw new CaseControlException(413,"CONTROL.HTTP.BODY_BOUND","Control input exceeds its finite bound.");
        using var output=new MemoryStream();var buffer=new byte[8192];int count;
        while((count=await http.Request.Body.ReadAsync(buffer,token))>0)
        {if(output.Length+count>65536)throw new CaseControlException(413,"CONTROL.HTTP.BODY_BOUND","Control input exceeds its finite bound.");await output.WriteAsync(buffer.AsMemory(0,count),token);}
        return output.ToArray();
    }
}
