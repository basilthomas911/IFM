using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using MessagePack;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.EventModelActor;

var mode = args[0];
var output = Path.GetFullPath(args[1]); Directory.CreateDirectory(output);
var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
Guid Identity(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0,16));
var scope = Identity("ES.Daily.ThreeStrategies.v1|IFM-EMULATOR-PAPER|development");
using var timeout = new CancellationTokenSource(TimeSpan.FromHours(4)); var token = timeout.Token;
if (mode == "preview")
{
    using var manifest = JsonDocument.Parse(File.ReadAllText(args[2]));
    var calendar = new CmeFuturesMarketSessionCalendar();
    foreach (var item in manifest.RootElement.GetProperty("Entries").EnumerateArray().Take(args.Length > 3 ? int.Parse(args[3]) : int.MaxValue))
    {
        var day = DateOnly.Parse(item.GetProperty("Date").GetString()!);
        string Text(string key) => item.GetProperty(key).GetString()!;
        var id = new EsDailySessionEntityId(scope, day, Text("Contract"), "RawWithInitialBarCalibration.v1");
        using var trades = File.OpenRead(Text("TradesPath")); using var warmup = File.OpenRead(Text("WarmupPath"));
        var bounds = calendar.GetSession(day);
        var open = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(9,30)),TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var closeMinute=item.GetProperty("FlattenMinute").GetInt32();
        var flatten=TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(closeMinute/60,closeMinute%60)),TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var summary = EsDailyArchiveReplay.Calculate(id,open,flatten,EsDailyArchiveImportReader.Bars(warmup),
            EsDailyArchiveImportReader.Trades(trades,EsDailyArchiveReplay.Ns(bounds.StartUtc.UtcDateTime),EsDailyArchiveReplay.Ns(bounds.EndUtc.UtcDateTime),item.GetProperty("InstrumentId").GetInt64()),true,"VerifiedLocalOriginalTradesAndWarmup",token);
        File.WriteAllText(Path.Combine(output,$"preview-{day:yyyy-MM-dd}.json"),JsonSerializer.Serialize(summary,json));
        Console.WriteLine($"PREVIEW {day:yyyy-MM-dd} eligible={summary.Eligible} rows={summary.SourceOrdinal} morning={summary.MorningRows.Length} waves={summary.Waves.Length} reason={summary.EligibilityReason}");
    }
    return;
}
await using var producer = new NatsActorProducer(new NatsProducerOptions { Url="nats://localhost:4222" },NullLogger.Instance);
await producer.StartAsync(new(ActorType.Query,"EsDailyBootstrapOperator"),token);
var actors = new UIActorService(producer);
if(mode=="rollover-inspect"){await RolloverInspect.RunAsync(args,producer,actors,token);return;}
if(mode is "rollover-prepare" or "rollover-publish" or "rollover-activate"){await RolloverStage.RunAsync(args,producer,actors,token);return;}
if(mode=="resume")
{
    var original=MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(File.ReadAllBytes(Path.Combine(output,"deployment-request.msgpack")));
    var revision=long.Parse(args[2]);
    var command=new ResumeEsDailyDeploymentCommand { CommandId=Identity($"operator-resume|{original.EntityId.Format()}|{revision}"),EntityId=original.EntityId,ExpectedRevision=revision,
        Subject=new(ActorType.Command,ResumeEsDailyDeploymentCommand.Actor,ResumeEsDailyDeploymentCommand.Verb,original.EntityId.Format()) };
    var result=await actors.RequestAsync<ResumeEsDailyDeploymentCommand,EsDailyDeploymentId>(command,token);
    if(!result.Success)throw new InvalidOperationException("Deployment resume rejected: "+result.ErrorMessage);
    Console.WriteLine("Committed deployment resume checkpoint; all original history, publication identities and receipts preserved.");return;
}
if(mode=="financial")
{
    var api=new PortfolioFinancialApi(producer);
    var readScope=new FinancialReadScope { PortfolioId=101,Access=new("ES/Daily bootstrap verification",["PortfolioAdministrator"]) };
    var configuration=await api.GetFinancialLedgerConfigurationAsync(readScope,new(),token);
    var balance=await api.GetTrialBalanceAsync(readScope,new(),token);
    var capacity=await api.GetCapacityUsageAsync(readScope,new(),token);
    if(!configuration.Success||!balance.Success||!capacity.Success)throw new InvalidOperationException("Financial verification read failed.");
    File.WriteAllText(Path.Combine(output,"financial-configuration.json"),JsonSerializer.Serialize(configuration,json));
    File.WriteAllText(Path.Combine(output,"financial-trial-balance.json"),JsonSerializer.Serialize(balance,json));
    File.WriteAllText(Path.Combine(output,"financial-capacity.json"),JsonSerializer.Serialize(capacity,json));
    Console.WriteLine("Read-only financial configuration, trial balance and capacity captured.");return;
}
if(mode is "prepare-four" or "deploy-four" or "verify-four")
{
    var file=Path.Combine(output,"deployment-request.msgpack");
    var api=new ParameterSetsApi(producer);
    var ownerScope=EsDailyParameterScopeModel.Create("IFM-EMULATOR-PAPER",701,101);
    async Task<ParameterSetVersion> Read(ParameterVersionRef r)
    { var x=await api.VersionAsync(r,token);return x.Success&&x.Value is {} v?v:throw new InvalidOperationException("Exact publication unavailable"); }
    if(mode=="prepare-four" && !File.Exists(file))
    {
        var assigned=await api.AssignmentAsync(ownerScope,token);
        if(!assigned.Success||assigned.Value?.Assignment is not {Enabled:true} assignment)throw new InvalidOperationException("Enabled prior assignment required");
        var rootVersion=await Read(assignment.Reference);var root=((EsDailyPortfolioParameterValue)rootVersion.Parameters!).Value;
        var previous=new List<EsDailyStrategyParameterSet>();
        foreach(var reference in root.Strategies)previous.Add(((EsDailyStrategyParameterValue)(await Read(reference)).Parameters!).Value);
        var guard=((EsDailyMorningGuardParameterValue)(await Read(root.Guard!)).Parameters!).Value;
        var filter=((EsDailyFailureFilterParameterValue)(await Read(root.Filter!)).Parameters!).Value;
        var risk=JsonSerializer.Deserialize<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.EsDailyStopRiskPolicy>(File.ReadAllText(args[2]),json)!;risk.Validate();
        var calendar=new CmeFuturesMarketSessionCalendar();var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var day=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,eastern));
        while(!calendar.IsTradingDate(day))day=day.AddDays(1);
        var contract=await new MarketDataQueryApi(producer).GetOnTheRunFuturesContractAsync("ES");
        if(!contract.Success||contract.Value is not {Symbol:"ES",Currency:"USD",Multiplier:"50"} instrument)throw new InvalidOperationException("ES contract metadata unavailable");
        File.WriteAllText(Path.Combine(output,"on-the-run-contract.json"),JsonSerializer.Serialize(instrument,json));
        var id=new EsDailySessionEntityId(root.ParameterSetId,day,instrument.ContractId,guard.SourceLineage);
        var history=await actors.RequestAsync<EsDailyHistoryDefinition,GetEsDailyHistoryQuery>(new(){History=id.HistoryId,Subject=new(ActorType.Query,GetEsDailyHistoryQuery.Actor,GetEsDailyHistoryQuery.Verb,id.HistoryId.Format())},token);
        if(!history.Success||history.Value is null)throw new InvalidOperationException("Genuine committed history required");
        File.WriteAllText(Path.Combine(output,"history-before.json"),JsonSerializer.Serialize(history.Value,json));
        var month=new DateOnly(day.Year,day.Month,1);var first=month.AddMonths(-6);
        var roster=Enumerable.Range(0,month.DayNumber-first.DayNumber).Select(x=>first.AddDays(x)).Where(calendar.IsTradingDate).ToArray();
        if(roster.Any(d=>!history.Value.Sessions.Any(x=>x.Date==d)))throw new InvalidOperationException("Complete prior six-month calendar roster required");
        var set=await api.StateAsync(root.ParameterSetId,token);var version=set.Value!.Versions.Max(x=>x.Reference.Version)+1;
        var deployment=new EsDailyDeploymentId(Identity($"four-strategy-stop-risk|{root.ParameterSetId:N}|{version}"));
        var command=new BeginEsDailyDeploymentCommand {CommandId=Identity("begin|"+deployment.Format()),EntityId=deployment,
            Subject=new(ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,deployment.Format()),
            Request=new(){SessionId=id,PublishExecutionCatalog=true,ExpectedAssignmentRevision=assigned.Value.Revision,
                Portfolio=root with {Version=version},
                Strategies=Enum.GetValues<EsDailyStrategyKind>().Select(kind=>{
                    var old=previous.SingleOrDefault(x=>x.Kind==kind);
                    return (old??EsDailyStrategyParameterSet.Create(kind)) with {ParameterSetId=old?.ParameterSetId??EsDailyExecutionCatalog.Id("strategy/"+kind),
                        Version=(old?.Version??0)+1,Workflow=EsDailyExecutionCatalog.Workflow(kind,risk,2)};}).ToArray(),
                Filter=filter,GuardSetId=guard.ParameterSetId,GuardVersion=guard.Version+1,
                GuardCalculation=new(){CommandId=Identity("guard|"+deployment.Format()),EntityId=id.HistoryId,ExpectedRevision=history.Value.Revision,ForecastMonth=month,ExpectedSessions=roster,
                    Subject=new(ActorType.Command,CalculateEsDailyGuardCommand.Actor,CalculateEsDailyGuardCommand.Verb,id.HistoryId.Format())},
                Activation=new(){SourceEpoch=Identity("live-source|"+id.Format()),RthOpenUtc=TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new(9,30)),eastern),
                    FlattenUtc=EsDailySessionCoordinator.FlattenAt(calendar,day),CalendarVersion="ES.Daily.ExchangeCalendar.v1"}}};
        File.WriteAllBytes(file,MessagePackSerializer.Serialize(command));
        File.WriteAllText(Path.Combine(output,"deployment-request.json"),JsonSerializer.Serialize(command,json));
        File.WriteAllText(Path.Combine(output,"prior-assignment.json"),JsonSerializer.Serialize(assigned,json));
        Console.WriteLine($"PREPARED four-strategy publication version {version} for {id.Format()}; no mutation sent.");return;
    }
    var original=MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(File.ReadAllBytes(file));
    if(mode=="deploy-four")
    {var reply=await actors.RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(original,token);if(!reply.Success)throw new InvalidOperationException(reply.ErrorMessage);}
    var deadline=DateTime.UtcNow.AddMinutes(mode=="deploy-four"?8:1);
    do
    {
        var assignment=await api.AssignmentAsync(ownerScope,token);
        var active=await actors.RequestAsync<EsDailySessionDefinition,GetEsDailySessionQuery>(new(){Session=original.Request.SessionId,Subject=new(ActorType.Query,GetEsDailySessionQuery.Actor,GetEsDailySessionQuery.Verb,original.Request.SessionId.Format())},token);
        if(assignment.Success&&assignment.Value?.Assignment is {Enabled:true} a&&a.Reference.Version==original.Request.Portfolio.Version&&active.Value is {Activation.CaptureOnly:false,Activation.MorningBear.IsResearchedPolicy:true} session
            &&session.Activation.AssignmentRevision==a.Revision&&!session.SourceInputsIncomplete)
        {
            var root=(EsDailyPortfolioParameterValue)(await Read(a.Reference)).Parameters!;
            if(root.Value.Strategies.Length!=4)throw new InvalidOperationException("Four strategy publications required");
            foreach(var child in root.Value.Strategies){var v=await Read(child);File.WriteAllText(Path.Combine(output,$"verified-{child.SetId:N}.json"),JsonSerializer.Serialize(v.Parameters,v.Parameters!.GetType(),json));}
            File.WriteAllText(Path.Combine(output,"verified-assignment.json"),JsonSerializer.Serialize(assignment,json));
            File.WriteAllText(Path.Combine(output,"verified-session.json"),JsonSerializer.Serialize(session,json));
            Console.WriteLine($"VERIFIED four published/assigned ES/Daily strategies, emulator only; session {session.Id.Format()}, assignment revision {a.Revision}, prior eligible sessions {session.Activation.PriorEligibleSessions.Length}.");return;
        }
        await Task.Delay(1000,token);
    }while(DateTime.UtcNow<deadline);
    throw new TimeoutException("Four-strategy publication/assignment/session activation not yet verified; preserved saga checkpoints require inspection.");
}
if(mode=="inspect")
{
    var result=await new ParameterSetsApi(producer).StateAsync(Guid.Parse(args[2]),token);
    Console.WriteLine(JsonSerializer.Serialize(new {result.Success,result.ErrorCode,result.ErrorMessage,Versions=result.Value?.Versions.Select(v=>new {v.Reference,v.Status,ActualHash=v.Parameters is null?null:ParameterValueCodec.Hash(v.Parameters),Typed=v.Parameters is null?default:JsonSerializer.SerializeToElement(v.Parameters,v.Parameters.GetType(),json)})},json));return;
}
if(mode=="audit")
{
    var api=new ParameterSetsApi(producer); var references=new ReferenceQueryApi(producer);
    var assignment=await api.AssignmentAsync(EsDailyParameterScopeModel.Create("IFM-EMULATOR-PAPER",701,101),token);
    if(!assignment.Success||assignment.Value?.Assignment is not {} assigned)throw new InvalidOperationException("Assignment missing");
    File.WriteAllText(Path.Combine(output,"assignment.json"),JsonSerializer.Serialize(assignment,json));
    var root=await api.VersionAsync(assigned.Reference,token);
    if(!root.Success||root.Value?.Parameters is not EsDailyPortfolioParameterValue value)throw new InvalidOperationException("Root missing");
    File.WriteAllText(Path.Combine(output,"root.json"),JsonSerializer.Serialize(root.Value,json));
    foreach(var reference in value.Value.Strategies.Concat([value.Value.Filter!,value.Value.Guard!]))
    {
        var version=await api.VersionAsync(reference,token); if(!version.Success||version.Value is null)throw new InvalidOperationException("Dependency missing");
        File.WriteAllText(Path.Combine(output,$"parameter-{reference.SetId:N}.json"),JsonSerializer.Serialize(version.Value,json));
        File.WriteAllText(Path.Combine(output,$"typed-{reference.SetId:N}.json"),JsonSerializer.Serialize(version.Value.Parameters,version.Value.Parameters!.GetType(),json));
        if(version.Value.Parameters is EsDailyStrategyParameterValue strategy && strategy.Value.Workflow is {} workflow)
        {
            var catalog=await references.QueryStrategyCatalogAsync(new(CatalogQueryOperation.Exact,Key:workflow.Deployment),token);
            if(!catalog.Success)throw new InvalidOperationException(catalog.ErrorMessage);
            File.WriteAllText(Path.Combine(output,$"execution-{strategy.Value.Kind}.json"),catalog.Value!);
        }
    }
    for(var offset=0;offset<2000;)
    {
        var legacy=await api.LegacyVersionsAsync(offset,token); if(!legacy.Success||legacy.Value is null)throw new InvalidOperationException("Legacy policy read failed");
        foreach(var policy in legacy.Value.Where(x=>x.Reference.Kind.Contains("Risk",StringComparison.OrdinalIgnoreCase)))
            File.WriteAllText(Path.Combine(output,$"risk-{policy.Reference.SetId:N}-{policy.Reference.Version}.json"),JsonSerializer.Serialize(policy,json));
        if(legacy.Value.Length==0)break; offset+=legacy.Value.Length;
    }
    Console.WriteLine("Read-only current root, exact dependencies, execution graphs and risk policy inventory saved.");return;
}
if(mode=="verify")
{
    var api=new ParameterSetsApi(producer);
    var assignment=await api.AssignmentAsync(EsDailyParameterScopeModel.Create("IFM-EMULATOR-PAPER",701,101),token);
    File.WriteAllText(Path.Combine(output,"verified-assignment.json"),JsonSerializer.Serialize(assignment,json));
    if(!assignment.Success||assignment.Value?.Assignment is not { Enabled:true } assigned)throw new InvalidOperationException("Enabled ES/Daily bundle assignment is missing.");
    async Task<ParameterSetVersion> Published(ParameterVersionRef reference)
    {
        var read=await api.StateAsync(reference.SetId,token);
        if(!read.Success||read.Value?.Versions.SingleOrDefault(v=>v.Reference==reference) is not { Status:ParameterVersionStatus.Published } version)
            throw new InvalidOperationException("Required published parameter version is missing: "+reference);
        File.WriteAllText(Path.Combine(output,$"verified-parameter-{reference.SetId:N}.json"),JsonSerializer.Serialize(version,json));
        if(version.Parameters is not null)File.WriteAllText(Path.Combine(output,$"verified-values-{reference.SetId:N}.json"),JsonSerializer.Serialize(version.Parameters,version.Parameters.GetType(),json));
        return version;
    }
    var rootVersion=await Published(assigned.Reference);
    if(rootVersion.Parameters is not EsDailyPortfolioParameterValue root||!root.Value.Enabled||root.Value.Environment!=TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator
        ||root.Value.MaximumContracts!=1||root.Value.AccountAlias!="IFM-EMULATOR-PAPER"||root.Value.FundId!=701||root.Value.PortfolioId!=101)
        throw new InvalidOperationException("ES/Daily emulator scope does not match the requested deployment.");
    if(root.Value.Strategies.Length!=3||root.Value.Filter is null||root.Value.Guard is null)throw new InvalidOperationException("Incomplete three-strategy bundle.");
    foreach(var reference in root.Value.Strategies)await Published(reference);
    await Published(root.Value.Filter);await Published(root.Value.Guard);
    var command=MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(File.ReadAllBytes(Path.Combine(output,"deployment-request.msgpack")));
    var session=await actors.RequestAsync<EsDailySessionDefinition,GetEsDailySessionQuery>(new() { Session=command.Request.SessionId,
        Subject=new(ActorType.Query,GetEsDailySessionQuery.Actor,GetEsDailySessionQuery.Verb,command.Request.SessionId.Format()) },token);
    if(!session.Success||session.Value is not { Activation.CaptureOnly:false })throw new InvalidOperationException("Trading session activation is missing.");
    File.WriteAllText(Path.Combine(output,"verified-active-session.json"),JsonSerializer.Serialize(session.Value,json));
    Console.WriteLine("VERIFIED published root, three strategies, failure filter, genuine-history guard and trading-session activation.");return;
}
if (mode == "inventory")
{
    var api = new PortfolioQueryApi(producer);
    var portfolios = await api.GetPortfoliosAsync(PortfolioOperatingState.Active,200,cancellationToken:token);
    File.WriteAllText(Path.Combine(output,"portfolios.json"),JsonSerializer.Serialize(portfolios,json));
    foreach(var p in portfolios.Value?.Items ?? [])
    {
        var funds=await api.GetFundsAsync(p.PortfolioId,FundOperatingState.Active,200,cancellationToken:token);
        File.WriteAllText(Path.Combine(output,$"funds-{p.PortfolioId}.json"),JsonSerializer.Serialize(funds,json));
        var policy=await api.GetActivePolicyAsync(p.PortfolioId,token);
        File.WriteAllText(Path.Combine(output,$"policy-{p.PortfolioId}.json"),JsonSerializer.Serialize(policy,json));
        foreach(var fund in funds.Value?.Items ?? [])
        {
            File.WriteAllText(Path.Combine(output,$"assignments-{fund.FundId}.json"),JsonSerializer.Serialize(await api.GetAssignmentsAsync(p.PortfolioId,fund.FundId,fund.FundMandateVersion,token),json));
            File.WriteAllText(Path.Combine(output,$"allocation-{fund.FundId}.json"),JsonSerializer.Serialize(await api.GetFundAllocationAsync(p.PortfolioId,fund.FundId,token),json));
            File.WriteAllText(Path.Combine(output,$"risk-envelope-{fund.FundId}.json"),JsonSerializer.Serialize(await api.GetFundRiskEnvelopeAsync(p.PortfolioId,fund.FundId,DateTime.UtcNow,token),json));
        }
    }
    var references=new ReferenceQueryApi(producer);
    foreach(var kind in Enum.GetValues<StrategyCatalogKind>())
    {
        var catalog=await references.QueryStrategyCatalogAsync(new(CatalogQueryOperation.List,kind,Limit:200),token);
        File.WriteAllText(Path.Combine(output,$"catalog-{kind}.json"),catalog.Success?catalog.Value!:JsonSerializer.Serialize(catalog,json));
    }
    Console.WriteLine("Read-only portfolio inventory completed.");return;
}
if(mode=="deploy")
{
    var file=Path.Combine(output,"deployment-request.msgpack");
    BeginEsDailyDeploymentCommand command;
    if(File.Exists(file)) command=MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(File.ReadAllBytes(file));
    else
    {
        var calendar=new CmeFuturesMarketSessionCalendar();var day=DateOnly.FromDateTime(DateTime.UtcNow);
        while(!calendar.IsTradingDate(day))day=day.AddDays(1);
        var month=new DateOnly(day.Year,day.Month,1);var first=month.AddMonths(-6);
        var historyId=new EsDailyHistoryEntityId(scope,"RawWithInitialBarCalibration.v1");
        var history=await actors.RequestAsync<EsDailyHistoryDefinition,GetEsDailyHistoryQuery>(new() { History=historyId,
            Subject=new(ActorType.Query,GetEsDailyHistoryQuery.Actor,GetEsDailyHistoryQuery.Verb,historyId.Format()) },token);
        if(!history.Success||history.Value is null)throw new InvalidOperationException("Committed genuine history is required before deployment.");
        var roster=Enumerable.Range(0,month.DayNumber-first.DayNumber).Select(i=>first.AddDays(i)).Where(calendar.IsTradingDate).ToArray();
        if(roster.Any(date=>!history.Value.Sessions.Any(s=>s.Date==date)))throw new InvalidOperationException("Incomplete prior-six-month calendar roster.");
        var id=new EsDailySessionEntityId(scope,day,"ES20261218",historyId.SourceLineage);
        var deployment=new EsDailyDeploymentId(Identity($"initial-deployment|{scope:N}|{month:yyyy-MM}"));
        var parameters=new ParameterSetsApi(producer);
        var assigned=await parameters.AssignmentAsync(EsDailyParameterScopeModel.Create("IFM-EMULATOR-PAPER",701,101),token);
        if(!assigned.Success||assigned.Value is null)throw new InvalidOperationException("Assignment owner read failed.");
        var open=TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(9,30)),TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        command=new() { CommandId=Identity($"begin|{deployment.Format()}"),EntityId=deployment,
            Subject=new(ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,deployment.Format()),
            Request=new() { SessionId=id,PublishExecutionCatalog=true,ExpectedAssignmentRevision=assigned.Value.Revision,
                Portfolio=new() { ParameterSetId=scope,Version=1,Enabled=true,AccountAlias="IFM-EMULATOR-PAPER",PortfolioId=101,FundId=701 },
                Strategies=EsDailyPolicyIds.LegacyKinds.Select(kind=>new EsDailyStrategyParameterSet { ParameterSetId=EsDailyExecutionCatalog.Id("strategy/"+kind),Version=1,Kind=kind,
                    Workflow=EsDailyExecutionCatalog.Workflow(kind),EntryWindows=kind switch { EsDailyStrategyKind.MorningBull=>[new(570,660)],EsDailyStrategyKind.AfternoonBullFade=>[new(810,900)],_=>[new(810,900),new(900,945)] } }).ToArray(),
                Filter=new() { ParameterSetId=EsDailyExecutionCatalog.Id("filter"),Version=1 },GuardSetId=EsDailyExecutionCatalog.Id("guard"),GuardVersion=1,
                GuardCalculation=new() { CommandId=Identity($"guard|{deployment.Format()}"),EntityId=historyId,ExpectedRevision=history.Value.Revision,ForecastMonth=month,ExpectedSessions=roster,
                    Subject=new(ActorType.Command,CalculateEsDailyGuardCommand.Actor,CalculateEsDailyGuardCommand.Verb,historyId.Format()) },
                Activation=new() { SourceEpoch=Identity($"live-source|{id.Format()}"),RthOpenUtc=open,FlattenUtc=EsDailySessionCoordinator.FlattenAt(calendar,day),CalendarVersion="ES.Daily.ExchangeCalendar.v1" } } };
        File.WriteAllBytes(file,MessagePackSerializer.Serialize(command));
        File.WriteAllText(Path.Combine(output,"deployment-request.json"),JsonSerializer.Serialize(command,json));
    }
    var result=await actors.RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(command,token);
    if(!result.Success)throw new InvalidOperationException("Deployment rejected: "+result.ErrorMessage);
    var sessionId=command.Request.SessionId;var deadline=DateTime.UtcNow.AddMinutes(8);
    do
    {
        var read=await actors.RequestAsync<EsDailySessionDefinition,GetEsDailySessionQuery>(new() { Session=sessionId,
            Subject=new(ActorType.Query,GetEsDailySessionQuery.Actor,GetEsDailySessionQuery.Verb,sessionId.Format()) },token);
        if(read.Success&&read.Value is { Activation.CaptureOnly:false } active)
        {
            File.WriteAllText(Path.Combine(output,"activated-session.json"),JsonSerializer.Serialize(active,json));
            Console.WriteLine($"ACTIVATED {sessionId.Format()} assignment={active.Activation.AssignmentId} revision={active.Activation.AssignmentRevision}");return;
        }
        await Task.Delay(1000,token);
    }while(DateTime.UtcNow<deadline);
    throw new TimeoutException("Deployment not activated; inspect committed deployment checkpoints. No order was requested.");
}
if(mode is "import" or "import-complete-inactive")
{
    var bytes=File.ReadAllBytes(args[2]);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
    using var manifest=JsonDocument.Parse(bytes);
    foreach(var item in manifest.RootElement.GetProperty("Entries").EnumerateArray())
    {
        var day=DateOnly.Parse(item.GetProperty("Date").GetString()!);
        var id=new EsDailySessionEntityId(scope,day,item.GetProperty("Contract").GetString()!,"RawWithInitialBarCalibration.v1");
        long? existingRevision=null;
        if(mode=="import-complete-inactive")
        {
            var existing=await actors.RequestAsync<EsDailySessionDefinition,GetEsDailySessionQuery>(new() {Session=id,EntityId=id,
                Subject=new(ActorType.Query,GetEsDailySessionQuery.Actor,GetEsDailySessionQuery.Verb,id.Format())},token);
            if(existing.Success && existing.Value is { } current)
            {
                if(current is {Completed:true,ArchiveImport:not null})
                {
                    if(current.ArchiveImport.ManifestSha256!=hash||current.ArchiveImport.EntryKey!=item.GetProperty("Key").GetString())
                        throw new InvalidOperationException($"Historical repair provenance conflict for {day}");
                    Console.WriteLine($"ALREADY IMPORTED {day:yyyy-MM-dd}");continue;
                }
                if(current.Completed||current.CapacityDecisionId is not null||current.Decisions.Length!=0||current.Settlements.Length!=0)
                    throw new InvalidOperationException($"Historical repair refused trading activity or completion for {day}");
                existingRevision=current.Revision;
            }
            else if(existing.ErrorMessage!="ES_DAILY.SESSION_NOT_FOUND")throw new InvalidOperationException("Historical repair owner read failed: "+existing.ErrorMessage);
        }
        var command=new ImportEsDailyArchiveSessionCommand { EntityId=id,ManifestSha256=hash,EntryKey=item.GetProperty("Key").GetString()!,ExistingSessionRevision=existingRevision,
            CommandId=Identity($"archive-import|{id.Format()}|{hash}"+(existingRevision is{} revision?$"|repair-{revision}":"")),Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ImportEsDailyArchiveSessionCommand.Verb,id.Format()) };
        var result=await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command,token);
        if(!result.Success)throw new InvalidOperationException($"Import {day}: {result.ErrorMessage}");
        var query=new GetEsDailyHistoryQuery { History=id.HistoryId,Subject=new(ActorType.Query,GetEsDailyHistoryQuery.Actor,GetEsDailyHistoryQuery.Verb,id.HistoryId.Format()) };
        EsDailyHistoryDefinition? history=null;
        var deadline=DateTime.UtcNow.AddMinutes(2);
        do { var read=await actors.RequestAsync<EsDailyHistoryDefinition,GetEsDailyHistoryQuery>(query,token);history=read.Value;
            if(history?.Sessions.Any(s=>s.Date==day)==true)break;await Task.Delay(100,token); }while(DateTime.UtcNow<deadline);
        if(history?.Sessions.Any(s=>s.Date==day)!=true)throw new TimeoutException($"Import {day}: committed history handoff not observed.");
        File.WriteAllText(Path.Combine(output,"committed-history.json"),JsonSerializer.Serialize(history,json));
        Console.WriteLine($"COMMITTED {day:yyyy-MM-dd} revision={history.Revision} sessions={history.Sessions.Length}");
    }
    return;
}
throw new ArgumentException("Expected preview, inventory, financial, import, import-complete-inactive, deploy or verify.");
