using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Authenticates every file-bound startup preparation before infrastructure admission. The detached
/// qualification clock checks the declared business cut; it never advances the application's actual clock.</summary>
public static class ReplayCaseFilePreflight
{
    public static void RequireIndicatorSeedSnapshot(ReplayEsDataset dataset,ReplayApplicationPreset preset)
    {
        if(preset.IndicatorSeedAsOfUtc is not {} asOf||asOf.Offset!=TimeSpan.Zero||asOf>dataset.BusinessStartUtc
            ||asOf<dataset.BusinessStartUtc.AddMinutes(-5)||asOf.UtcTicks%TimeSpan.TicksPerMinute!=0
            ||preset.IndicatorSeedAvailabilityContract!="ControlledBarIntervalEnd.v1")
            throw new InvalidDataException("HARNESS.INDICATOR_SNAPSHOT.EXPLICIT_COMPLETED_INTERVAL_CONTRACT_REQUIRED");
    }
    public static async Task ValidateAsync(ReplayEsDataset dataset,ReplayApplicationPreset preset,CancellationToken token=default)
    {
        RequireIndicatorSeedSnapshot(dataset,preset);
        if(preset.CaseData is not {} data)throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.AUTHORED_CASE_REQUIRED");
        HarnessCaseReader.Validate(data);ReplayNormalMarketCoverage.RequireDataset(data,dataset);
        if(data.StartUtc!=dataset.BusinessStartUtc||data.ExclusiveEndUtc!=dataset.BusinessExclusiveEndUtc||preset.WorkloadProfile!="DailyFutures.v1")
            throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.CUT_OR_WORKLOAD");
        var clock=new ReplayTimeProvider(dataset.BusinessStartUtc,new(Guid.NewGuid(),1));
        async Task Verify(ReplayLocalFile input){await using var lease=await VerifiedReplayArchive.OpenAsync(input.Path,input.Bytes,input.Sha256,token).ConfigureAwait(false);}
        await Verify(dataset.NativeLibrary);await Verify(dataset.ReplayExecutable??throw new ReplayNoCoverageException("SeparateRustFileReplayProcess"));
        await Verify(preset.HistoricalManifest);
        var primary=new ReplayCompanionFuture(dataset.OriginalDefinitions,dataset.Definitions,dataset.OriginalWarmup,dataset.Warmup,dataset.MarketArchives,dataset.Contract,dataset.ProviderSymbol,dataset.Instrument,dataset.Publisher,dataset.AdditionalWarmup);
        foreach(var series in new[]{primary}.Concat(dataset.CompanionFutures??[]))
        {
            await Verify(new(series.Definitions.PreparedPath,series.Definitions.PreparedLength,series.Definitions.PreparedSha256));
            foreach(var source in new[]{series.Warmup}.Concat((series.AdditionalWarmup??[]).Select(row=>row.Prepared)))
                await Verify(new(source.PreparedPath,source.PreparedLength,source.PreparedSha256));
        }
        foreach(var source in data.Sources)
        {
            // The case's source package root is the same root used by the historical/reference file owners.
            var packageRoot=dataset.ReferenceData?.PackageRoot??dataset.Historical?.PackageRoot??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.SOURCE_ROOT_REQUIRED");
            var path=Path.GetFullPath(Path.Combine(packageRoot,source.RelativePath));
            if(!path.StartsWith(Path.GetFullPath(packageRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.ESCAPING_SOURCE");
            await Verify(new(path,source.Bytes,source.Sha256));
        }
        if(dataset.ReferenceData is {} reference)_=new ReplayReferenceData(reference,clock);
        else throw new ReplayNoCoverageException("NormalReferenceDataPackage");
        if(dataset.Historical is {} history)
            _=new ReplayHistoricalProvider(history.PackageRoot,history.Inputs,clock,new(clock.Identity.RunId,1,Path.Combine(history.PackageRoot,"preflight-unused-mutable")));
        else throw new ReplayNoCoverageException("NormalHistoricalDataPackage");
        var profileInput=preset.CapabilityProfile??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.PROFILE_REQUIRED");await Verify(profileInput);
        if(profileInput.Sha256!=ReplayRuntimeCapabilityAdmission.DailyFuturesProfileSha256)throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.HOST_PROFILE_PIN");
        var profile=new HarnessCapabilityProfile(await File.ReadAllBytesAsync(profileInput.Path,token),profileInput.Sha256,ReplayRuntimeCapabilityAdmission.Dr1Manifest);
        if(preset.Resources!=profile.Read().ResourceLimits||preset.Resources?.StartupCausalReceiptLimit!=ReplayRuntimeCapabilityAdmission.DailyFuturesStartupCausalReceiptLimit)
            throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.STARTUP_RESOURCE_LIMIT_PIN");
        if(data.ReferenceManifestSha256!=profile.Sha256)throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.CASE_PROFILE_PIN");
        foreach(var component in profile.Read().Components)
        {
            var actual=data.Components.SingleOrDefault(row=>row.Id==component.Id)??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.COMPONENT_MISSING");
            bool Same(string[] first,string[] second)=>first.Order(StringComparer.Ordinal).SequenceEqual(second.Order(StringComparer.Ordinal));
            if(!Same(component.Dependencies,actual.Dependencies)||!Same(component.SourceIds,actual.SourceIds)||!Same(component.RequiredApiSignatures,actual.RequiredApiSignatures)
                ||!Same(component.LogicalTimerOwners,actual.LogicalTimerOwners)||!Same(component.ExternalEffects,actual.ExternalEffects))
                throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.COMPONENT_CHANGED");
        }
        if(profile.Read().Roots.Except(data.Roots,StringComparer.Ordinal).Any())throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.PROFILE_ROOT_MISSING");
        var regime=await ReplayRegimeProfileArchive.LoadAsync(preset.RegimeProfiles??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.REGIME_REQUIRED"),clock,token);
        var assessment=await ReplayAssessmentProfileArchive.LoadAsync(preset.AssessmentProfiles??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.ASSESSMENT_REQUIRED"),clock,token);
        assessment.RequireCoverage(data.StartUtc,data.ExclusiveEndUtc,regime);
        var parameterInput=preset.ParameterImport??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.PARAMETERS_REQUIRED");await Verify(parameterInput);
        ReplayParameterStartupPreparation.RequirePinnedPublications(data,new(await File.ReadAllBytesAsync(parameterInput.Path,token),parameterInput.Sha256));
        var calendars=new[]{dataset.EconomicCalendar??throw new ReplayNoCoverageException("EconomicCalendarAvailableAtStartup")}.Concat(dataset.AdditionalEconomicCalendars??[]).ToArray();
        foreach(var calendar in calendars)
        {
            await Verify(calendar);
            using var document=JsonDocument.Parse(await File.ReadAllBytesAsync(calendar.Path,token));
            var asOf=document.RootElement.GetProperty("AsOfUtc").GetDateTimeOffset();
            // Later declared releases may be authenticated offline, but only their own publication cut can consume them.
            var validationClock=new ReplayTimeProvider(asOf,new(Guid.NewGuid(),1));
            _=await ReplayEconomicCalendarImport.OpenAsync(calendar.Path,calendar.Bytes,calendar.Sha256,validationClock,
                DispatchProxy.Create<IActorService,NoEffects>(),DispatchProxy.Create<IDownloadLogCommandApi,NoEffects>(),token);
        }
        var fixture=preset.PreparedHistoryFixture??throw new InvalidDataException("HARNESS.FILE_PREFLIGHT.PREPARED_HISTORY_REQUIRED");
        _=EsDailyPreparedHistoryFixture.Load(fixture.Path,fixture.Bytes,fixture.Sha256,preset.HistoricalManifest.Sha256,dataset.ValueDate);
    }
    public static object DiagnosePreparedHistory(ReplayApplicationPreset preset,DateOnly date)
    {
        var fixture=preset.PreparedHistoryFixture??throw new InvalidDataException("Prepared history required");
        var value=JsonSerializer.Deserialize<EsDailyPreparedHistoryData>(File.ReadAllBytes(fixture.Path))!;
        var current=EsDailyPreparedHistoryFixture.ImplementationSha256();
        var features=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value.Entries)));
        return new{VersionMatches=value.Version==EsDailyPreparedHistoryFixture.Version,DateMatches=value.ValueDate==date,
            ManifestMatches=value.HistoricalManifestSha256==preset.HistoricalManifest.Sha256,
            CapturedImplementation=value.ImplementationSha256,CurrentImplementation=current,ImplementationMatches=value.ImplementationSha256==current,
            CapturedFeatures=value.FeaturesSha256,CurrentSerializedFeatures=features,FeaturesMatch=value.FeaturesSha256==features,
            Sessions=value.Entries.Length,OriginalCacheUnmodified=true,Runtime=Environment.Version.ToString()};
    }
    public class NoEffects:DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod,object?[]? args)=>throw new InvalidOperationException("HARNESS.FILE_PREFLIGHT.EFFECT_FORBIDDEN:"+targetMethod?.Name);
    }
}
