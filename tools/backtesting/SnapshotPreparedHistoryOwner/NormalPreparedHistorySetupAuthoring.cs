using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotPreparedHistoryOwner;
/// <summary>Normal metadata authoring from explicit owned identities and original roster, not observed readiness.</summary>
public static class NormalPreparedHistorySetupAuthoring
{
 public static NormalPreparedHistorySetupInput Author(Guid runId,long controlGeneration,Guid clockGeneration,
  Guid declaredNativeEpoch,string manifestSha,DateOnly valueDate,string exactContract,string accountAlias,
  int portfolioId,int fundId,PreparedHistorySetupRow[] originalRows,EsDailyStopRiskPolicy explicitStopRiskPolicy,IMarketSessionCalendar actualCalendar)
 {
  if(declaredNativeEpoch==Guid.Empty||string.IsNullOrWhiteSpace(accountAlias)||portfolioId<=0||fundId<=0||exactContract.Length!=10||!exactContract.StartsWith("ES",StringComparison.Ordinal))throw new InvalidDataException("PREPARED.SETUP.EXPLICIT_METADATA_SUBJECT");
  explicitStopRiskPolicy.Validate();
  Guid Stable(string role)=>new(SHA256.HashData(Encoding.UTF8.GetBytes($"NormalPreparedHistorySetup.v1/{runId:N}/{controlGeneration}/{manifestSha}/{role}")).AsSpan(0,16));
  var historyId=new EsDailyHistoryEntityId(runId,"RawWithInitialBarCalibration.v1");var sessionId=new EsDailySessionEntityId(runId,valueDate,exactContract,historyId.SourceLineage);var id=new EsDailyDeploymentId(Stable("deployment"));var month=new DateOnly(valueDate.Year,valueDate.Month,1);var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
  var command=new BeginEsDailyDeploymentCommand{CommandId=Stable("begin"),EntityId=id,Subject=new(ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,id.Format()),Request=new(){SessionId=sessionId,PublishExecutionCatalog=true,ExpectedAssignmentRevision=0,
   Portfolio=new(){ParameterSetId=runId,Version=1,Enabled=true,AccountAlias=accountAlias,PortfolioId=portfolioId,FundId=fundId},
   Strategies=Enum.GetValues<EsDailyStrategyKind>().Select(kind=>EsDailyStrategyParameterSet.Create(kind) with{ParameterSetId=EsDailyExecutionCatalog.Id("strategy/"+kind),Version=1,Workflow=EsDailyExecutionCatalog.Workflow(kind,explicitStopRiskPolicy),EntryWindows=kind switch{EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear=>[new(570,660)],EsDailyStrategyKind.AfternoonBullFade=>[new(810,900)],_=>[new(810,900),new(900,945)]}}).ToArray(),
   Filter=new(){ParameterSetId=EsDailyExecutionCatalog.Id("filter"),Version=1},GuardSetId=EsDailyExecutionCatalog.Id("guard"),GuardVersion=1,
   GuardCalculation=new(){CommandId=Stable("guard"),EntityId=historyId,ExpectedRevision=0,ForecastMonth=month,ExpectedSessions=originalRows.Select(r=>r.Date).Where(d=>d<month).Order().ToArray(),Subject=new(ActorType.Command,CalculateEsDailyGuardCommand.Actor,CalculateEsDailyGuardCommand.Verb,historyId.Format())},
   Activation=new(){SourceEpoch=declaredNativeEpoch,RthOpenUtc=TimeZoneInfo.ConvertTimeToUtc(valueDate.ToDateTime(new(9,30)),eastern),FlattenUtc=EsDailySessionCoordinator.FlattenAt(actualCalendar,valueDate),CalendarVersion="ES.Daily.ExchangeCalendar.v1"}}};
  var input=new NormalPreparedHistorySetupInput(1,runId,controlGeneration,clockGeneration,manifestSha,valueDate,originalRows,command);NormalPreparedHistorySetupOwner.Validate(input);return input;
 }
}
