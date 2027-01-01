using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using MessagePack;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyStagedPreparationCorrection(string AppliedHistoryHash,string StagedHistoryHash,long ObservedAvailableNs,string Disposition,string RequiredAuthority,string? AppliedPreparationIdentity=null,string? StagedPreparationIdentity=null);
public sealed record EsDailyAuthorizedSnapshotProjection(string Contract, DateOnly Session, string AuthorityHash,
 long AvailableNs, EsDailyField<EsDailyResolvedConfiguration> Configuration, EsDailyPreparedHistoryPublication? History, string Diagnostic, EsDailyField<EsDailyInstrumentSession>? InstrumentSession=null,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>? WorkflowTargets=null,EsDailyStagedPreparationCorrection? Correction=null,EsDailyPreparedHistoryPublication? AppliedGuardHistory=null,EsDailyPreparedHistoryPublication? AppliedH2History=null);

/// <summary>Background owning reads; capture reads immutable memory and never activates a session or broker authority.</summary>
public sealed class EsDailySnapshotPreparationOwner(IServiceProvider services, IConfiguration config,
 IMarketSessionCalendar calendar, TimeProvider clock, ILogger<EsDailySnapshotPreparationOwner> logger, EsDailySnapshotPreparationMemory memory) : BackgroundService
{
 readonly EsDailySnapshotPreparation preparation=new(64);
 readonly Lazy<string> implementationIdentity=new(()=>string.Join("/",new[]{typeof(EsDailyHistoryCalculations).Assembly.Location,typeof(EsDailyHistoryDefinition).Assembly.Location,calendar.GetType().Assembly.Location}.Select(path=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))))));
 public int CalculationCount=>preparation.CalculationCount;
 long calendarQuerySequence;
 protected override async Task ExecuteAsync(CancellationToken token)
 {
  // Supplied-snapshot/replay profiles must explicitly schedule authorized preparation; never start physical polling.
  if(clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)return;
  using var timer=new PeriodicTimer(TimeSpan.FromSeconds(15));
  do{await RefreshScheduledAsync(token).ConfigureAwait(false);}while(await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
 }
 /// <summary>One background owning-read cycle. Capture only schedules descriptors; never calls this method.</summary>
 public async Task RefreshScheduledAsync(CancellationToken token)
 {
   // Startup/session/month/rollover/reference changes are observed by background owning reads.
   try{
    var current=await services.GetRequiredService<IMarketDataQueryApi>().GetOnTheRunFuturesContractAsync("ES").WaitAsync(token).ConfigureAwait(false);
    if(current.Success&&current.Value is {} front)memory.Schedule(front.ContractId,calendar.GetValueDate(clock.GetUtcNow()));
   }catch(OperationCanceledException)when(token.IsCancellationRequested){return;}catch(Exception e){logger.LogDebug("Current ES preparation source unavailable: {Reason}",e.Message);}

   var work=memory.Requests();
   foreach(var item in work)try{await RefreshAsync(item.Item1,item.Item2,token).ConfigureAwait(false);}
   catch(OperationCanceledException)when(token.IsCancellationRequested){return;}
   catch(Exception e){logger.LogWarning("Snapshot preparation remains unavailable: {Reason}",e.Message);}
 }
 public Task RefreshAsync(string contract,DateOnly date,CancellationToken token)=>RefreshCoreAsync(contract,date,null,token);
 /// <summary>Explicit cold preparation expiry; normal published policy retirements still bound the resolved workflow.</summary>
 public Task RefreshUntilAsync(string contract,DateOnly date,DateTime expiryUtc,CancellationToken token)
 {
  if(expiryUtc.Kind!=DateTimeKind.Utc||expiryUtc<=clock.GetUtcNow().UtcDateTime)throw new ArgumentException("Explicit future UTC preparation expiry required.");
  return RefreshCoreAsync(contract,date,expiryUtc,token);
 }
 async Task RefreshCoreAsync(string contract,DateOnly date,DateTime? expiryUtc,CancellationToken token)
 {
  // Resolve genuine owners on the background path, independently of session activation and trading readiness.
  var parameters=services.GetRequiredService<IParameterSetsApi>();
  var account=services.GetRequiredService<EsDailyConfiguredAccountScope>();
  var scope=EsDailyParameterScopeModel.Create(account.AccountAlias,config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:FundId",0),config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId",0));
  var reply=await parameters.AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
  if(reply.Success&&reply.Value is {Failure:AssignedEsDailyBundleFailure.None,Assignment:{Enabled:false} paused}&&paused.Scope==scope){
   var pausedHash=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(paused)));
   var disabled=new EsDailyResolvedConfiguration{BundleId=Text(paused.Reference.SetId.ToString("D")),PolicyVersion=Text(paused.Reference.Version.ToString(CultureInfo.InvariantCulture)),Enabled=EsDailyField<EsDailyFlag>.Present(new(false)),ContentSha256=Text(pausedHash)};
   memory.Publish(new(contract,date,pausedHash,Now(),EsDailyField<EsDailyResolvedConfiguration>.Present(disabled,new(){SourceId=Text(paused.AssignmentId.ToString("D")),SourceVersion=Text(paused.Revision.ToString(CultureInfo.InvariantCulture)),PayloadSha256=Text(pausedHash),AvailableNs=Number(Now()),ClockDomain=Text("UTC")}),null,"AuthoritativeAssignmentDisabled"));return;
  }
  if(!reply.Success||reply.Value is not {Failure:AssignedEsDailyBundleFailure.None} bundle||bundle.Root?.Parameters is not EsDailyPortfolioParameterValue portfolio||bundle.Assignment is not {} assignment||assignment.Reference!=bundle.Root.Reference||assignment.Scope!=scope){
   memory.Publish(new(contract,date,"Unavailable",Now(),EsDailyField<EsDailyResolvedConfiguration>.Missing("Exact authorized assignment/publication unavailable."),null,"AuthorizationUnavailable"));return;
  }
  var hash=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(bundle)));
  var sourceReferenceHash=hash;
  var receipt=new EsDailySourceReceipt{SourceId=Text(bundle.Root.Reference.SetId.ToString("D")),SourceVersion=Text(bundle.Root.Reference.Version.ToString(CultureInfo.InvariantCulture)),PayloadSha256=Text(bundle.Root.Reference.PayloadSha256),ClockDomain=Text("UTC"),AvailableNs=Number(bundle.Root.PublishedAtUtc is {} published?checked((published.ToUniversalTime().Ticks-DateTime.UnixEpoch.Ticks)*100):null)};
  var configuration=new EsDailyResolvedConfiguration{BundleId=Text(bundle.Root.Reference.SetId.ToString("D")),PolicyVersion=Text(bundle.Root.Reference.Version.ToString(CultureInfo.InvariantCulture)),ContentSha256=Text(bundle.Root.Reference.PayloadSha256),Enabled=EsDailyField<EsDailyFlag>.Present(new(portfolio.Value.Enabled&&assignment.Enabled)),MaximumQuantity=Number(portfolio.Value.MaximumContracts,"contracts"),PublicationReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};
  EsDailyBoundFundingRecipe? funding=null;
  var limits=services.GetRequiredService<EsDailyCanonicalLimits>();
  try{funding=await EsDailyCandidateFundingBinding.ReadAsync(config,limits,token).ConfigureAwait(false);}
  catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}catch(Exception error){logger.LogWarning("Candidate funding recipe is unavailable: {Category}",error.GetType().Name);}
  var sourceNow=clock.GetUtcNow().UtcDateTime;
  var workflowTargets=await (expiryUtc is{} until
   ?EsDailySnapshotWorkflowConfiguration.ResolveUntilAsync(services,bundle,configuration,date,sourceNow,until,token,funding)
   :EsDailySnapshotWorkflowConfiguration.ResolveAsync(services,bundle,configuration,date,sourceNow,token,funding)).ConfigureAwait(false);
  // Source preparation is independent of legacy workflow enablement/admission. No per-trigger owning reads.
  if(services.GetService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionEventRiskAdapter>() is {} calendarSource){
   var policies=workflowTargets.Values.Select(t=>EsDailySnapshotCalendarPublication.TryConfiguration(t.Configuration?.Value)).Where(p=>p is not null).DistinctBy(p=>(p!.HighImpactBeforeMinutes,p.HighImpactAfterMinutes,p.RateDecisionBeforeMinutes,p.RateDecisionAfterMinutes));
   foreach(var policy in policies)try{
    var sourceAt=clock.GetUtcNow().UtcDateTime;
    await calendarSource.WarmSourceFactsAsync(policy!,sourceAt,token).ConfigureAwait(false);
    if(services.GetService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionCalendarFactsCache>() is {} calendarFacts)
     EsDailySnapshotCalendarPublication.PrimeRuntime(calendarFacts,policy!,sourceAt,clock.GetUtcNow().UtcDateTime,limits);
   }
   catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}catch(Exception error){logger.LogDebug("Independent calendar source facts unavailable: {Category}",error.GetType().Name);}
  }
  var recipeHash=EsDailyCanonical.Hash(new EsDailyCanonicalValue.List(workflowTargets.OrderBy(t=>t.Key).Select(t=>(EsDailyCanonicalValue)new EsDailyCanonicalValue.String(t.Key+":"+(t.Value.Configuration?.Value?.ContentSha256.Value??t.Value.Configuration?.Reason??"Unavailable"))).ToImmutableArray()),limits);
  hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(workflowTargets,EsDailySnapshotJson.CreateOptions())),limits);
  var guard=bundle.Children.Select(p=>p.Parameters).OfType<EsDailyMorningGuardParameterValue>().SingleOrDefault()?.Value;
  EsDailyPreparedHistoryPublication? history=null;var diagnostic="PreparationMissing";
  try{if(guard is not null){
   var source=services.GetRequiredService<EsDailySourceReadStore>();
   var id=new EsDailyHistoryEntityId(bundle.Root.Reference.SetId,guard.SourceLineage);
   var checkpoint=await source.HistorySnapshotAsync(id,token).ConfigureAwait(false);
   if(checkpoint is not null){
    if(checkpoint.Definition.Id!=id||checkpoint.EventLogId<=0||checkpoint.StreamVersion<=0)throw new InvalidDataException("ES_DAILY.PREPARATION_HISTORY_SOURCE_IDENTITY_CONFLICT");
    var month=new DateOnly(date.Year,date.Month,1);var start=month.AddMonths(-6);
    var expected=Enumerable.Range(0,month.DayNumber-start.DayNumber).Select(n=>start.AddDays(n)).Where(calendar.IsTradingDate).ToImmutableArray();
    var prior=new List<DateOnly>();
    for(var day=date.AddDays(-1);day>=start&&prior.Count<5;day=day.AddDays(-1)){
     if(!calendar.IsTradingDate(day))continue;var row=checkpoint.Definition.Sessions.SingleOrDefault(s=>s.Date==day);
     if(row is null){prior.Add(day);break;}if(row.Eligible)prior.Add(day);
    }
    var fence=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((checkpoint.EventLogId,checkpoint.StreamVersion,checkpoint.Definition))));
    var key=new EsDailyPreparationKey(scope.ToString()!,contract,date,recipeHash,id.SourceLineage,implementationIdentity.Value,fence,sourceReferenceHash);
    history=preparation.Prepare(key,checkpoint.Definition,expected,prior.Order().ToImmutableArray(),Now(),Now());
    diagnostic="AuthorizedProjectionWithExplicitMissingWorkflowSettings";
   }
  }
  }catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}catch(Exception error){diagnostic="HistoryUnavailable: "+error.GetType().Name;}
  EsDailyField<EsDailyInstrumentSession> instrument=EsDailyField<EsDailyInstrumentSession>.Missing("Authoritative instrument/calendar publication unavailable.");
  try{var market=services.GetRequiredService<IMarketDataQueryApi>();
  var exact=await market.GetFuturesContractAsync(contract).WaitAsync(token).ConfigureAwait(false);
  var definitionAvailableNs=Now();
  if(exact.Success&&exact.Value is {} exactDefinition)
   workflowTargets=workflowTargets.ToImmutableDictionary(x=>x.Key,x=>EsDailySnapshotFutureDefinitionProjection.Apply(x.Value,contract,exactDefinition,definitionAvailableNs));
  var front=await market.GetOnTheRunFuturesContractAsync(portfolio.Value.Scope.Root).WaitAsync(token).ConfigureAwait(false);
  if(exact.Success&&exact.Value is {} definition&&definition.ContractId==contract&&front.Success&&front.Value is {} current){
   var rolloverHash=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(current)));
   var rollover=new EsDailySourceReceipt{SourceId=Text(current.ContractId),PayloadSha256=Text(rolloverHash),AvailableNs=Number(Now()),ClockDomain=Text("UTC")};
   var trading=calendar.IsTradingDate(date);var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
   var value=new EsDailyInstrumentSession{Contract=Text(definition.ContractId),ValueDate=Text(date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)),CalendarId=Text(calendar.GetType().FullName!),ExchangeTimezone=Text(eastern.Id),IsTradingSession=EsDailyField<EsDailyFlag>.Present(new(trading)),Currency=Text(definition.Currency),Multiplier=decimal.TryParse(definition.Multiplier,System.Globalization.NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var contractMultiplier)?Decimal(contractMultiplier,"USD/point"):new(){Status=EsDailyFieldStatus.SourceFault,Reason="Owning contract multiplier is not an exact decimal.",RawDiagnostic=definition.Multiplier},TickSize=Decimal(portfolio.Value.Scope.TickSize,"points"),RolloverReceipt=EsDailyField<EsDailySourceReceipt>.Present(rollover)};
   if(trading){var bounds=calendar.GetSession(date);var close=TimeZoneInfo.ConvertTime(bounds.EndUtc,eastern).TimeOfDay;var shortened=close<new TimeSpan(16,0,0);var open=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9,30)),eastern);var flatten=EsDailySessionCoordinator.FlattenAt(calendar,date,bundle.Children.Select(x=>x.Parameters).OfType<EsDailyStrategyParameterValue>().Select(x=>x.Value));value=value with{RthStartNs=Number(checked((open.Ticks-DateTime.UnixEpoch.Ticks)*100)),FlattenNs=Number(checked((flatten.Ticks-DateTime.UnixEpoch.Ticks)*100)),IsShortened=EsDailyField<EsDailyFlag>.Present(new(shortened))};}
   instrument=EsDailyField<EsDailyInstrumentSession>.Present(value,EsDailySnapshotSessionCalendarReceipt.Create(calendar,value,Now(),Interlocked.Increment(ref calendarQuerySequence)));
  }
  }catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}catch(Exception error){instrument=EsDailyField<EsDailyInstrumentSession>.Missing("Instrument source unavailable: "+error.GetType().Name);}
  hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(workflowTargets,EsDailySnapshotJson.CreateOptions())),limits);
  memory.Publish(new(contract,date,hash,Now(),EsDailyField<EsDailyResolvedConfiguration>.Present(configuration,receipt),history,diagnostic,instrument,workflowTargets));
 }
 long Now()=>checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static EsDailyField<EsDailyNumber> Decimal(decimal value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,unit,"AuthorizedInstrumentPolicy.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Number(long? value,string unit="nanoseconds")=>value is null?new():EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"AuthorizedPublicationProjection.v1",ExactText:value.Value.ToString(CultureInfo.InvariantCulture)));
}
