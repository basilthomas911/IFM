using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.Replay;
using System.Reflection;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

public sealed class NormalDedicatedInputCoverageTests
{
    static readonly DateTimeOffset Cut=new(2026,11,4,14,25,0,TimeSpan.Zero);
    [Fact] public async Task Actual_normal_parameter_preflight_validates_all_authored_steps_then_stops_before_any_owner_effect()
    {
        var archive=ActualParameters();var evidence=await NormalDedicatedInputCoverage.ValidateParameterPreflightAsync(archive,Cut.AddMilliseconds(100));
        Assert.True(evidence["allStepsValidatedBeforeFirstOwnerApi"]!.GetValue<bool>());Assert.Equal(0,evidence["mutationsExecuted"]!.GetValue<int>());Assert.Equal("CreateAsync",evidence["preventedApi"]!.GetValue<string>());
    }
    [Theory][InlineData("late-revision")][InlineData("future")]
    public async Task Invalid_late_plan_step_is_rejected_before_the_first_owner_boundary(string fault)
    {
        var plan=ActualParameters().Read();var steps=plan.Steps.ToArray();steps[^1]=fault=="future"?steps[^1] with{AvailableAtUtc=Cut.AddSeconds(1)}:steps[^1] with{ExpectedRevision=99};
        var bytes=ReplayParameterImportArchive.Write(plan with{Steps=steps});var archive=new ReplayParameterImportArchive(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));
        await Assert.ThrowsAsync<InvalidDataException>(()=>NormalDedicatedInputCoverage.ValidateParameterPreflightAsync(archive,Cut.AddMilliseconds(100)));
    }
    [Fact] public async Task Scheduled_future_calendar_event_is_valid_when_actual_is_unknown_and_creation_is_causal()
    {Assert.Equal(1,await NormalDedicatedInputCoverage.ValidateCalendarCausalityAsync(Calendar(),Cut));}
    [Theory][InlineData("future-creation")][InlineData("future-actual")]
    public async Task Original_calendar_fact_cannot_expose_future_actuals_or_invisible_rows(string fault)
    {await Assert.ThrowsAsync<InvalidDataException>(()=>NormalDedicatedInputCoverage.ValidateCalendarCausalityAsync(Calendar(fault),Cut));}
    [Fact] public async Task Actual_normal_calendar_preflight_requires_entire_requested_range_before_first_owner_api()
    {
        var root=Root();var dataset=JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,".artifacts","w02-contracts","morning-bull-profit-v2","worker-adapter-payload.json")))!["Dataset"]!;var file=dataset["EconomicCalendar"]!;var hash=file["Sha256"]!.GetValue<string>();var bytes=File.ReadAllBytes(Path.Combine(root,".artifacts","w02-contracts","content",hash));
        var clock=new ReplayTimeProvider(JsonNode.Parse(bytes)!["AsOfUtc"]!.GetValue<DateTimeOffset>(),new(Guid.NewGuid(),1));var path=Path.Combine(Path.GetTempPath(),"ifm-calendar-preflight-"+Guid.NewGuid().ToString("N")+".json");await File.WriteAllBytesAsync(path,bytes);
        try
        {
            var importer=await ReplayEconomicCalendarImport.OpenAsync(path,bytes.Length,hash,clock,DispatchProxy.Create<IActorService,NormalDedicatedInputCoverage.PreventEffects>(),DispatchProxy.Create<IDownloadLogCommandApi,NormalDedicatedInputCoverage.PreventEffects>(),default);
            var scope=dataset["ReferenceData"]!["Calendar"]!;var from=DateOnly.Parse(scope["FromInclusive"]!.GetValue<string>());var through=DateOnly.Parse(scope["ToInclusive"]!.GetValue<string>());
            var proof=await NormalDedicatedInputCoverage.ValidateCalendarRangeBeforeEffectsAsync(importer,from,through);Assert.True(proof["allRequestedDatesValidatedBeforeOwnerApi"]!.GetValue<bool>());Assert.Equal(0,proof["commandsExecuted"]!.GetValue<int>());
            await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>NormalDedicatedInputCoverage.ValidateCalendarRangeBeforeEffectsAsync(importer,from,through.AddDays(1)));
        }
        finally{File.Delete(path);}
    }
    static byte[] Calendar(string? fault=null)
    {
        var original=new EconomicCalendarsImportedCompleteEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EconomicCalendars=[new EconomicCalendarReadModel{
            EventDate=fault=="wrong-clock-kind"?DateTime.SpecifyKind(Cut.UtcDateTime.AddHours(1),DateTimeKind.Unspecified):Cut.UtcDateTime.AddHours(1),
            CreatedOn=fault=="future-creation"?Cut.UtcDateTime.AddSeconds(1):Cut.UtcDateTime.AddHours(-1),Actual=fault=="future-actual"?"123":null,EventName="Scheduled controlled release",CountryCode="US"}]};
        var row=new ReplayEconomicCalendarImport.CalendarEvent(DateOnly.FromDateTime(Cut.UtcDateTime),Cut,Cut,original.CommandId,original.Id,new string('0',64),42,1,"unused",typeof(EconomicCalendarsImportedCompleteEvent).AssemblyQualifiedName!,Convert.ToBase64String(EventLogMessagePackCodec.Shared.Serialize(original)));
        return JsonSerializer.SerializeToUtf8Bytes(new ReplayEconomicCalendarImport.CalendarArchive(1,"OriginalAcceptedEconomicCalendarEvents",Cut,[row]));
    }
    static ReplayParameterImportArchive ActualParameters()
    {
        var root=Root();
        var descriptor=JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,".artifacts","w02-contracts","morning-bull-profit-v2","execution.json")))!["policyPublications"]![0]!;
        var hash=descriptor["sha256"]!.GetValue<string>();return new(File.ReadAllBytes(Path.Combine(root,".artifacts","w02-contracts","content",hash)),hash);
    }
    static string Root(){var root=AppContext.BaseDirectory;while(!Directory.Exists(Path.Combine(root,".artifacts","w02-contracts")))root=Directory.GetParent(root)?.FullName??throw new DirectoryNotFoundException("Controlled package artifacts required.");return root;}
}


