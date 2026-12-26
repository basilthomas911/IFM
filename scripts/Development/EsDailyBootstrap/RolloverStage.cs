using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.EventModelActor;

static class RolloverStage
{
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    sealed record FilePin(long Bytes,string Sha256);
    sealed record Metadata(ParameterVersionRef PriorRoot,long PriorRevision,Guid PriorAssignmentId,string OldPlanSha256,
        string CurrentContract,DateOnly SessionDate,Guid DraftCommandId,Guid PublishCommandId);
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    static void NewJson(string path,object value){using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(file,value,value.GetType(),Json);file.Flush(true);}
    static void Require(bool valid,string reason){if(!valid)throw new InvalidOperationException("ROLLOVER."+reason);}
    static DateOnly Today()=>DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("America/New_York")).DateTime);
    static async Task<ParameterSetVersion> Exact(ParameterSetsApi api,ParameterVersionRef reference,CancellationToken token)
    {var read=await api.VersionAsync(reference,token);Require(read.Success&&read.Value?.Reference==reference&&read.Value.Status==ParameterVersionStatus.Published,"EXACT_PUBLICATION_REQUIRED");return read.Value!;}

    public static async Task RunAsync(string[] args,NatsActorProducer producer,UIActorService actors,CancellationToken token)
    {
        var mode=args[0];var output=Path.GetFullPath(args[1]);var api=new ParameterSetsApi(producer);
        if(mode=="rollover-prepare")
        {
            if(args.Length!=3)throw new ArgumentException("rollover-prepare <new-output> <inspection-directory>");
            Require(!Directory.EnumerateFileSystemEntries(output).Any(),"EMPTY_PREPARATION_DIRECTORY_REQUIRED");
            var inspection=Path.GetFullPath(args[2]);var old=JsonSerializer.Deserialize<EsDailyDeploymentDefinition>(File.ReadAllBytes(Path.Combine(inspection,"old-deployment-definition.json")),Json)!;
            var oldBytes=File.ReadAllBytes(EsDailyExecutionPlan.FilePath);var previous=JsonSerializer.Deserialize<EsDailyExecutionPlan>(oldBytes,Json)!;
            var scope=EsDailyParameterScopeModel.Create(previous.Account,previous.Fund,previous.Portfolio);
            var read=await api.AssignmentAsync(scope,token);Require(read.Success&&read.Value?.Assignment is {Enabled:true},"ENABLED_ASSIGNMENT_REQUIRED");var assigned=read.Value!.Assignment!;
            var rootVersion=await Exact(api,assigned.Reference,token);var root=((EsDailyPortfolioParameterValue)rootVersion.Parameters!).Value;
            Require(root.SingleActorExecution is {Enabled:true} profile&&profile.ExactContract==previous.Contract&&profile.GrantId==previous.GrantId
                &&profile.OwnerGeneration==previous.OwnerGeneration&&profile.PublishedPolicySourceEventId==previous.PublishedEventId,"OLD_PLAN_PROFILE_MISMATCH");
            Require(old.Receipt.Portfolio is {} oldReference&&oldReference.SetId==previous.SetId&&oldReference.Version==previous.Version&&oldReference.PayloadSha256==previous.Hash
                &&root.ParameterSetId==previous.SetId,"OLD_SOURCE_MISMATCH");
            var oldRoot=root with{Version=old.Request.Portfolio.Version,SingleActorExecution=old.Request.Portfolio.SingleActorExecution};
            Require(ParameterValueCodec.Hash(ParameterSetValue.From(oldRoot))==old.Receipt.Portfolio!.PayloadSha256,"CHILD_OR_POLICY_DRIFT");
            Require(root.Strategies.SequenceEqual(old.Receipt.Children[..old.Request.Strategies.Length])&&root.Filter==old.Receipt.Children[^2]&&root.Guard==old.Receipt.Children[^1],"CHILD_REFERENCE_DRIFT");
            foreach(var child in root.Strategies.Concat([root.Filter!,root.Guard!]))await Exact(api,child,token);
            var state=await api.StateAsync(root.ParameterSetId,token);Require(state.Success&&state.Value is not null,"PARAMETER_STATE_REQUIRED");
            var nextVersion=checked(state.Value!.Versions.Max(v=>v.Reference.Version)+1);var current=await new MarketDataQueryApi(producer).GetOnTheRunFuturesContractAsync("ES");
            Require(current.Success&&current.Value is {Symbol:"ES",Currency:"USD",Multiplier:"50"},"CURRENT_ES_REQUIRED");
            var date=Today();var calendar=new CmeFuturesMarketSessionCalendar();Require(calendar.IsTradingDate(date),"CURRENT_TRADING_DATE_REQUIRED");
            var session=new EsDailySessionEntityId(root.ParameterSetId,date,current.Value!.ContractId,old.Request.SessionId.SourceLineage);
            await Unpinned(actors,session,token);
            var disabled=root with{Version=nextVersion,SingleActorExecution=null};var value=ParameterSetValue.From(disabled);var sourceHash=ParameterValueCodec.Hash(value);
            var deployment=new EsDailyDeploymentId(Guid.NewGuid());var open=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(9,30)),TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
            var request=old.Request with{Portfolio=disabled,SessionId=session,ExpectedAssignmentRevision=assigned.Revision,PublishExecutionCatalog=false,
                Activation=old.Request.Activation with{SourceEpoch=Guid.NewGuid(),RthOpenUtc=open,FlattenUtc=EsDailySessionCoordinator.FlattenAt(calendar,date)}};
            // GuardCalculation and every strategy/filter/guard identity are the original committed request, unchanged.
            Require(request.GuardCalculation.EntityId==session.HistoryId&&request.GuardCalculation.ForecastMonth==new DateOnly(date.Year,date.Month,1),"ORIGINAL_MONTH_GUARD_REQUIRED");
            var begin=new BeginEsDailyDeploymentCommand{CommandId=EsDailyDeploymentCommands.Operation(deployment,"operator-begin"),EntityId=deployment,Request=request,
                Subject=new(ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,deployment.Format())};
            var plan=previous with{Version=nextVersion,Hash=sourceHash,PublishedEventId=0,FirstSession=date,Contract=session.Contract,
                GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),ExpectedAssignmentRevision=checked(assigned.Revision+1),Automatic=true};
            var draftId=EsDailyDeploymentCommands.Operation(deployment,$"draft/{value.SetId:N}/{value.Version}");var publishId=EsDailyDeploymentCommands.Operation(deployment,$"publish/{value.SetId:N}/{value.Version}");
            File.WriteAllBytes(Path.Combine(output,"original-plan.json"),oldBytes);
            File.WriteAllBytes(Path.Combine(output,"deployment-request.msgpack"),MessagePackSerializer.Serialize(begin));
            NewJson(Path.Combine(output,"deployment-request.json"),begin);NewJson(Path.Combine(output,"draft-plan.json"),plan);NewJson(Path.Combine(output,"prior-assignment.json"),assigned);
            NewJson(Path.Combine(output,"metadata.json"),new Metadata(assigned.Reference,assigned.Revision,assigned.AssignmentId,Hash(oldBytes),session.Contract,date,draftId,publishId));
            var pins=Directory.EnumerateFiles(output).ToDictionary(Path.GetFileName,p=>new FilePin(new FileInfo(p).Length,Hash(File.ReadAllBytes(p))));NewJson(Path.Combine(output,"frozen-inputs.json"),pins);
            Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,PreparedOnly=true,Contract=session.Contract,SourceVersion=nextVersion,ExpectedSourceAssignment=plan.ExpectedAssignmentRevision,HistoryNotQualified=true,Output=output}));return;
        }
        Require(mode is "rollover-publish" or "rollover-activate","UNKNOWN_MODE");
        var frozen=JsonSerializer.Deserialize<Dictionary<string,FilePin>>(File.ReadAllBytes(Path.Combine(output,"frozen-inputs.json")),Json)!;
        foreach(var pin in frozen){Require(Path.GetFileName(pin.Key)==pin.Key,"FROZEN_PATH_INVALID");var bytes=File.ReadAllBytes(Path.Combine(output,pin.Key));Require(bytes.LongLength==pin.Value.Bytes&&Hash(bytes)==pin.Value.Sha256,"FROZEN_INPUT_CHANGED");}
        var metadata=JsonSerializer.Deserialize<Metadata>(File.ReadAllBytes(Path.Combine(output,"metadata.json")),Json)!;
        var beginCommand=MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(File.ReadAllBytes(Path.Combine(output,"deployment-request.msgpack")));
        var draft=JsonSerializer.Deserialize<EsDailyExecutionPlan>(File.ReadAllBytes(Path.Combine(output,"draft-plan.json")),Json)!;
        var oldPlan=JsonSerializer.Deserialize<EsDailyExecutionPlan>(File.ReadAllBytes(Path.Combine(output,"original-plan.json")),Json)!;
        var sourceValue=ParameterSetValue.From(beginCommand.Request.Portfolio);var expectedSource=new ParameterVersionRef(sourceValue.SetId,sourceValue.Version,sourceValue.ComponentCode,ParameterValueCodec.Hash(sourceValue));
        Require(expectedSource.SetId==draft.SetId&&expectedSource.Version==draft.Version&&expectedSource.PayloadSha256==draft.Hash,"SOURCE_DRAFT_MISMATCH");
        Require(Hash(File.ReadAllBytes(EsDailyExecutionPlan.FilePath))==metadata.OldPlanSha256,"LIVE_OLD_PLAN_CHANGED");
        var resolved=await new MarketDataQueryApi(producer).GetOnTheRunFuturesContractAsync("ES");Require(resolved.Success&&resolved.Value?.ContractId==metadata.CurrentContract&&Today()==metadata.SessionDate,"CURRENT_CONTRACT_OR_DATE_CHANGED");
        var assignedRead=await api.AssignmentAsync(EsDailyParameterScopeModel.Create(draft.Account,draft.Fund,draft.Portfolio),token);
        Require(assignedRead.Success&&assignedRead.Value?.Assignment is {Enabled:true} a&&a.Revision==metadata.PriorRevision&&a.AssignmentId==metadata.PriorAssignmentId&&a.Reference==metadata.PriorRoot,"ASSIGNMENT_CHANGED");
        await Unpinned(actors,beginCommand.Request.SessionId,token);await CompleteRecentHistory(actors,beginCommand.Request.SessionId,token);
        if(mode=="rollover-publish")
        {
            Require(args.Length==2,"PUBLISH_ARGUMENTS");var stateRead=await api.StateAsync(draft.SetId,token);Require(stateRead.Success&&stateRead.Value is not null,"PARAMETER_STATE_REQUIRED");var state=stateRead.Value!;
            var version=state.Versions.SingleOrDefault(v=>v.Reference.Version==draft.Version);
            if(version is null){Require(state.Versions.Max(v=>v.Reference.Version)+1==draft.Version,"NEXT_VERSION_CHANGED");var saved=await api.SaveAsync(new(){CommandId=metadata.DraftCommandId,EntityId=new(draft.SetId),ExpectedRevision=state.Revision,
                ComponentCode=sourceValue.ComponentCode,SchemaVersion=sourceValue.SchemaVersion,Name=sourceValue.ComponentCode,Parameters=sourceValue},token);Require(saved.Success,"SAVE_FAILED");state=await WaitState(api,draft.SetId,draft.Version,ParameterVersionStatus.Draft,token);version=state.Versions.Single(v=>v.Reference.Version==draft.Version);}
            Require(version.Reference==expectedSource&&version.Status!=ParameterVersionStatus.Retired,"SOURCE_VERSION_CONFLICT");
            if(version.Status!=ParameterVersionStatus.Published){var published=await api.PublishAsync(new(){CommandId=metadata.PublishCommandId,EntityId=new(draft.SetId),ExpectedRevision=state.Revision,Version=draft.Version,
                ComponentCode=sourceValue.ComponentCode,SchemaVersion=sourceValue.SchemaVersion},token);Require(published.Success,"PUBLISH_FAILED");await WaitState(api,draft.SetId,draft.Version,ParameterVersionStatus.Published,token);}
            await Exact(api,expectedSource,token);NewJson(Path.Combine(output,"published-source.json"),new{Reference=expectedSource,metadata.PublishCommandId,OwnerStream=$"Command.ParameterSetCommand.{draft.SetId:N}",AssignmentChanged=false,GrantIssued=false});
            Console.WriteLine("Published source only. Read exact publication event by owner stream + PublishCommandId before activate.");return;
        }
        Require(args.Length==3&&long.TryParse(args[2],out var eventId)&&eventId>0,"POSITIVE_PUBLICATION_EVENT_ID_REQUIRED");
        var exact=await Exact(api,expectedSource,token);Require(exact.Parameters is EsDailyPortfolioParameterValue,"SOURCE_TYPED_VALUE_REQUIRED");
        var finalPlan=draft with{PublishedEventId=long.Parse(args[2])};_ =finalPlan.Draft(((EsDailyPortfolioParameterValue)exact.Parameters!).Value,expectedSource);
        using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(10)};using var status=JsonDocument.Parse(await http.GetStringAsync("http://localhost:22543/api/development/es-daily/rollover-status",token));
        var statusRoot=status.RootElement;JsonElement P(JsonElement e,string n)=>e.EnumerateObject().Single(p=>string.Equals(p.Name,n,StringComparison.OrdinalIgnoreCase)).Value;
        var livePlan=P(statusRoot,"Plan");Require(P(livePlan,"GrantId").GetGuid()==oldPlan.GrantId&&P(livePlan,"OwnerGeneration").GetGuid()==oldPlan.OwnerGeneration,"RETIREMENT_SCOPE_CHANGED");
        Require(P(statusRoot,"PendingGrant").ValueKind==JsonValueKind.Null&&P(statusRoot,"ActiveSession").ValueKind==JsonValueKind.Null,"OLD_OWNER_NOT_RETIRED");
        var ownership=P(statusRoot,"Ownership");var account=P(statusRoot,"Account");Require(!P(ownership,"ExclusiveOwnerActive").GetBoolean()&&P(account,"Complete").GetBoolean()&&P(account,"Positions").GetArrayLength()==0
            &&P(account,"AccountAlias").GetString()==draft.Account&&P(account,"Currency").GetString()=="USD","BROKER_NOT_FLAT_OR_FREE");
        NewJson(Path.Combine(output,"retirement-status-before-activation.json"),statusRoot);NewJson(Path.Combine(output,"reviewed-activation-plan.json"),finalPlan);
        var planPath=EsDailyExecutionPlan.FilePath;var staged=planPath+".rollover-"+beginCommand.EntityId.Format()+".tmp";var backup=planPath+".before-rollover-"+beginCommand.EntityId.Format()+".json";
        using(var file=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(file,finalPlan,Json);file.Flush(true);}
        Require(Hash(File.ReadAllBytes(planPath))==metadata.OldPlanSha256,"PLAN_CHANGED_BEFORE_REPLACE");File.Replace(staged,planPath,backup);
        var response=await actors.RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(beginCommand,token);NewJson(Path.Combine(output,"begin-deployment-response.json"),response);Require(response.Success,"BEGIN_FAILED_PLAN_RETAINED_FOR_REVIEW");
        Console.WriteLine("New exact plan installed and normal deployment requested. No trade submitted by this operator; verify actual native owner activation separately.");
    }

    static async Task Unpinned(UIActorService actors,EsDailySessionEntityId id,CancellationToken token)
    {
        var read=await actors.RequestAsync<EsDailySessionDefinition,GetEsDailySessionQuery>(new(){Session=id,EntityId=id,Subject=new(ActorType.Query,GetEsDailySessionQuery.Actor,GetEsDailySessionQuery.Verb,id.Format())},token);
        Require(read.Value is null&&(!read.Success&&read.ErrorMessage=="ES_DAILY.SESSION_NOT_FOUND"),"SESSION_ALREADY_PINNED_OR_QUERY_FAILED");
    }
    static async Task CompleteRecentHistory(UIActorService actors,EsDailySessionEntityId id,CancellationToken token)
    {
        var read=await actors.RequestAsync<EsDailyHistoryDefinition,GetEsDailyHistoryQuery>(new(){History=id.HistoryId,EntityId=id.HistoryId,Subject=new(ActorType.Query,GetEsDailyHistoryQuery.Actor,GetEsDailyHistoryQuery.Verb,id.HistoryId.Format())},token);
        Require(read.Success&&read.Value?.Id==id.HistoryId,"HISTORY_OWNER_REQUIRED");var history=read.Value!;var calendar=new CmeFuturesMarketSessionCalendar();var eligible=0;
        for(var day=id.Date.AddDays(-1);eligible<5&&day>=id.Date.AddYears(-1);day=day.AddDays(-1))
        {
            if(!calendar.IsTradingDate(day))continue;var row=history.Sessions.SingleOrDefault(s=>s.Date==day);Require(row is not null,"HISTORY_CALENDAR_GAP_"+day);
            Require(row!.SourceLineage==id.SourceLineage&&row.CompletionEventLogId>0&&row.CompletionStreamVersion>0&&row.CompletionEventId!=Guid.Empty,"HISTORY_COMPLETION_RECEIPT_REQUIRED_"+day);
            if(row.Eligible){Require(row.SourceResolution=="RawTrades.v1","HISTORY_ELIGIBLE_RAW_SOURCE_REQUIRED_"+day);eligible++;}
        }
        Require(eligible==5,"FIVE_ELIGIBLE_PRIOR_SESSIONS_REQUIRED");
    }
    static async Task<ParameterSetSnapshot> WaitState(ParameterSetsApi api,Guid set,int version,ParameterVersionStatus status,CancellationToken token)
    {
        var until=DateTime.UtcNow.AddSeconds(20);while(true){var read=await api.StateAsync(set,token);if(read.Success&&read.Value is {} state&&state.Versions.Any(v=>v.Reference.Version==version&&v.Status==status))return state;
            Require(DateTime.UtcNow<until,"PUBLICATION_PROJECTION_TIMEOUT");await Task.Delay(100,token);}
    }
}
