using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.CaseCoverage;

/// <summary>Read-only normal validators for startup inputs outside the market source manifest. No owner API can execute.</summary>
public static class NormalDedicatedInputCoverage
{
    public static async Task<JsonObject> QualifyAsync(AcceptedCasePackage package,ResolvedCasePackage resolved,JsonObject adapter,string scratch,CancellationToken token)
    {
        var preset=adapter["Preset"]!.AsObject();var dataset=adapter["Dataset"]!.AsObject();
        AcceptedCaseArtifact File(JsonNode? descriptor)=>package.Artifacts.Single(row=>row.ContentId==descriptor!["ContentId"]!.GetValue<string>()&&row.Sha256==descriptor["Sha256"]!.GetValue<string>()&&row.Bytes==descriptor["Bytes"]!.GetValue<long>());
        var parameters=File(preset["ParameterImport"]);if(parameters.SchemaId!="MessagePack.ParameterImport.v1")throw new InvalidDataException("Normal parameter import codec required.");
        var data=HarnessCaseReader.Read(JsonSerializer.SerializeToUtf8Bytes(preset["CaseData"]));var admission=DateTimeOffset.Parse(resolved.ReadDocument()["time"]!["admissionUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture);
        if(data.StartUtc!=admission)throw new InvalidDataException("Normal parameter generation cut does not match the accepted logical admission.");
        var archive=new ReplayParameterImportArchive(parameters.ReadBytes(),parameters.Sha256);ReplayParameterStartupPreparation.RequirePinnedPublications(data,archive);
        var preflight=await ValidateParameterPreflightAsync(archive,admission,token);
        var paths=new List<ReplayLocalFile>();
        foreach(var node in new[]{dataset["EconomicCalendar"]!}.Concat(dataset["AdditionalEconomicCalendars"]!.AsArray().Select(row=>row!)))
        {
            var artifact=File(node);if(artifact.SchemaId!="Json.EconomicCalendar.v1")throw new InvalidDataException("Normal original calendar event archive codec required.");
            var path=Path.Combine(scratch,artifact.Sha256+".calendar.json");await System.IO.File.WriteAllBytesAsync(path,artifact.ReadBytes(),token);paths.Add(new(path,artifact.Bytes,artifact.Sha256));
        }
        var timeline=await ReplayCalendarSourceTimeline.ReadAsync(paths,33,token);if(!timeline.Any(version=>version.AsOfUtc<=admission))throw new InvalidDataException("No original economic calendar archive is available at admission.");
        var calendarScope=dataset["ReferenceData"]!["Calendar"]!;var from=DateOnly.ParseExact(calendarScope["FromInclusive"]!.GetValue<string>(),"yyyy-MM-dd",CultureInfo.InvariantCulture);var through=DateOnly.ParseExact(calendarScope["ToInclusive"]!.GetValue<string>(),"yyyy-MM-dd",CultureInfo.InvariantCulture);
        var calendarFacts=new JsonArray();
        foreach(var version in timeline)
        {
            var clock=new ReplayTimeProvider(version.AsOfUtc,new(Guid.NewGuid(),1));
            var opened=await ReplayEconomicCalendarImport.OpenAsync(version.Source.Path,version.Source.Bytes,version.Source.Sha256,clock,DispatchProxy.Create<IActorService,PreventEffects>(),DispatchProxy.Create<IDownloadLogCommandApi,PreventEffects>(),token);
            var raw=await System.IO.File.ReadAllBytesAsync(version.Source.Path,token);var records=await ValidateCalendarCausalityAsync(raw,version.AsOfUtc,token);
            var range=await ValidateCalendarRangeBeforeEffectsAsync(opened,from,through,token);
            calendarFacts.Add(new JsonObject{["sha256"]=version.Source.Sha256,["asOfUtc"]=version.AsOfUtc.ToString("O"),["availableAtAdmission"]=version.AsOfUtc<=admission,["originalAcceptedEvents"]=opened.Evidence.Count,["calendarRows"]=records,["normalRequestedRange"]=range});
        }
        return new JsonObject{["parameterImportSha256"]=parameters.Sha256,["parameterPreflight"]=preflight,["calendarArchives"]=calendarFacts,
            ["normalTimelineValidated"]=true,["actorCommandsExecuted"]=0,["databaseWrites"]=0,["runtimeGenerationApplied"]=false,
            ["causalReleaseRule"]="Every original version remains unavailable until its authenticated AsOfUtc; future scheduled actual values and future CreatedOn are rejected."};
    }
    public static async Task<JsonObject> ValidateCalendarRangeBeforeEffectsAsync(ReplayEconomicCalendarImport importer,DateOnly from,DateOnly through,CancellationToken token=default)
    {
        try{await importer.ImportAsync(new FmpMarketDataImportRequest(from,through,false,true,["US"]),token);throw new InvalidDataException("Calendar preflight did not reach its protected owner boundary.");}
        catch(OwnerBoundaryPrevented prevented)
        {return new JsonObject{["fromInclusive"]=from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),["toInclusive"]=through.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),["allRequestedDatesValidatedBeforeOwnerApi"]=true,["preventedApi"]=prevented.Method,["commandsExecuted"]=0};}
    }
    public static async Task<JsonObject> ValidateParameterPreflightAsync(ReplayParameterImportArchive archive,DateTimeOffset admission,CancellationToken token=default)
    {
        var clock=new ReplayTimeProvider(admission,new(Guid.NewGuid(),1));using var frame=clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,Guid.NewGuid());
        var api=DispatchProxy.Create<IParameterSetsApi,PreventEffects>();
        try{await new ReplayParameterImport(api,clock).ImportAsync(archive,token);throw new InvalidDataException("A nonempty parameter import did not reach its protected owner API boundary.");}
        catch(OwnerBoundaryPrevented boundary)
        {
            var steps=archive.Read().Steps;
            return new JsonObject{["normalOwner"]=typeof(ReplayParameterImport).FullName,["steps"]=steps.Length,["allStepsValidatedBeforeFirstOwnerApi"]=true,["preventedApi"]=boundary.Method,["ownerApiCallsPrevented"]=1,["mutationsExecuted"]=0};
        }
    }
    public static Task<int> ValidateCalendarCausalityAsync(byte[] bytes,DateTimeOffset asOf,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();var archive=JsonSerializer.Deserialize<ReplayEconomicCalendarImport.CalendarArchive>(bytes,new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new InvalidDataException("Original calendar archive required.");
        if(archive.AsOfUtc!=asOf)throw new InvalidDataException("Calendar publication cut mismatch.");var count=0;
        foreach(var row in archive.Rows)
        {
            var original=EventLogMessagePackCodec.Shared.Deserialize<EconomicCalendarsImportedCompleteEvent>(row.EventVersion,Convert.FromBase64String(row.EventPayloadBase64));
            foreach(var record in original.EconomicCalendars)
            {
                if(record.CreatedOn.Kind!=DateTimeKind.Utc||record.CreatedOn>asOf.UtcDateTime||record.EventDate.Kind!=DateTimeKind.Utc||record.EventDate>asOf.UtcDateTime&&!string.IsNullOrWhiteSpace(record.Actual))
                    throw new InvalidDataException("Calendar row is not causally visible: future creation or an unpublished future actual value.");
                count++;
            }
        }
        return Task.FromResult(count);
    }
    public sealed class OwnerBoundaryPrevented(string method):Exception("Offline owner API boundary was intentionally prevented: "+method){public string Method{get;}=method;}
    public class PreventEffects:DispatchProxy
    {protected override object? Invoke(MethodInfo? method,object?[]? args)=>throw new OwnerBoundaryPrevented(method?.Name??"Unknown");}
}
