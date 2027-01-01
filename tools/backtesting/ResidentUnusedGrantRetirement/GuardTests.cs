using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace Ifm.ResidentUnusedGrantRetirement;
public static class GuardTests
{
 public static int Run()
 {
  var names=new List<string>();
  void Reject(string name,Action operation){try{operation();throw new Exception("GUARD_TEST.ACCEPTED_INVALID:"+name);}catch(InvalidDataException){names.Add(name);}}
  var s=new UnusedGrantScope(Guid.NewGuid(),1,Guid.NewGuid(),101,701,801,Guid.NewGuid(),Guid.NewGuid(),"UNIT-UNUSED","ES20261218","Emulator/UNIT-UNUSED/ES/Daily",100000,7,1,2,DateTime.SpecifyKind(new(2026,11,4,14,30,0),DateTimeKind.Utc));
  var grant=new EsDailyExecutionGrant{GrantId=s.GrantId,PortfolioId=s.PortfolioId,FundId=s.FundId,BookId=s.BookId,OwnerGeneration=s.OwnerGeneration,AccountAlias=s.Account,ExactContract=s.Contract,Lane=s.Lane};
  var settings=new BacktestingNormalFinancialSettings(s.Account,100000,2,TimeSpan.FromSeconds(2),FuturesCashAccountingPolicy.IntradayEsVariationMargin,1450,0,TimeSpan.Zero);
  var c=new EmulatorLedgerCheckpoint(100000,0,1,[],[],[],[],[],CommitRevision:2,IsolationScope:$"backtesting/{s.RunId:N}/1",AccountAlias:s.Account,
   FuturesCashPolicy:settings.FuturesCashPolicy,IntradayFuturesMarginPerContractUsd:1450,ReplaySlippageTicks:0,ReplayBrokerResponseLatencyTicks:0,SubmissionOwnerEpoch:1);
  var account=new BrokerAccountSnapshot(s.Account,"USD",100000,100000,true,false,1,s.BusinessUtc,[]){SourceSequence=2};
  var coverage=new BrokerSubmissionRecovery(s.Account,1,1,2,0,account,[],[],[],[]);
  var census=new NoExposureCensus(100000,0,0,0,0,0);
  Guards.Scope(s);Guards.Grant(s,grant,grant);Guards.Checkpoint(s,c);Guards.Economics(s,settings,c);Guards.Coverage(s,coverage);Guards.Census(s,census);
  Guards.Economics(s,settings,c with{ReplaySlippageTicks=null,ReplayBrokerResponseLatencyTicks=null});
  _=Program.BindRecordedAccount(settings,settings.Account+"-"+s.RunId.ToString("N"),s.RunId);
  Reject("unrecorded-account-alias",()=>Program.BindRecordedAccount(settings,"FOREIGN-ALIAS",s.RunId));
  Reject("foreign-run-generation",()=>Guards.Checkpoint(s with{Generation=2},c));
  Reject("foreign-source",()=>Guards.Scope(s with{SourceEpoch=Guid.Empty}));
  Reject("foreign-account",()=>Guards.Checkpoint(s with{Account="OTHER"},c));
  Reject("foreign-grant",()=>Guards.Grant(s,grant with{GrantId=Guid.NewGuid()},grant));
  Reject("changed-owner-generation",()=>Guards.Grant(s,grant with{OwnerGeneration=Guid.NewGuid()},grant));
  Reject("changed-portfolio",()=>Guards.Grant(s,grant with{PortfolioId=102},grant));
  Reject("changed-book",()=>Guards.Grant(s,grant with{BookId=802},grant));
  Reject("changed-fund",()=>Guards.Grant(s,grant with{FundId=702},grant));
  Reject("principal-model-default",()=>Guards.Economics(s,settings with{FuturesCashPolicy="LegacyPrincipal"},c));
  Reject("margin-model-mismatch",()=>Guards.Economics(s,settings with{IntradayFuturesMarginPerContractUsd=1000},c));
  Reject("slippage-mismatch",()=>Guards.Economics(s,settings with{SlippageTicks=1},c));
  Reject("latency-mismatch",()=>Guards.Economics(s,settings with{BrokerResponseLatency=TimeSpan.FromSeconds(1)},c));
  Reject("capital-profile-mismatch",()=>Guards.Economics(s,settings with{CapitalPolicyVersion="OTHER"},c));
  Reject("checkpoint-order",()=>Guards.Checkpoint(s,c with{Orders=[default!]}));
  Reject("checkpoint-operation-receipt",()=>Guards.Checkpoint(s,c with{Operations=[default!]}));
  Reject("checkpoint-position",()=>Guards.Checkpoint(s,c with{Positions=[default!]}));
  Reject("checkpoint-observation",()=>Guards.Checkpoint(s,c with{Observations=[default!]}));
  Reject("checkpoint-quote",()=>Guards.Checkpoint(s,c with{LatestQuotes=[default!]}));
  Reject("checkpoint-pending-dispatch",()=>Guards.Checkpoint(s,c with{PendingReplayOperations=[default!]}));
  Reject("cash-mismatch",()=>Guards.Coverage(s,coverage with{Account=account with{CashBalance=99999}}));
  Reject("currency-mismatch",()=>Guards.Coverage(s,coverage with{Account=account with{Currency="EUR"}}));
  Reject("incomplete-broker-coverage",()=>Guards.Coverage(s,coverage with{Account=account with{Complete=false}}));
  Reject("broker-owner-changed",()=>Guards.Coverage(s,coverage with{OwnerEpoch=2}));
  Reject("broker-order",()=>Guards.Coverage(s,coverage with{Orders=[default!]}));
  Reject("broker-receipt",()=>Guards.Coverage(s,coverage with{Receipts=[default!]}));
  Reject("broker-fill",()=>Guards.Coverage(s,coverage with{Observations=[default!]}));
  Reject("database-proposal",()=>Guards.Census(s,census with{Proposals=1}));
  Reject("database-order",()=>Guards.Census(s,census with{Orders=1}));
  Reject("database-position",()=>Guards.Census(s,census with{Positions=1}));
  Reject("database-fill",()=>Guards.Census(s,census with{Fills=1}));
  Reject("foreign-pending-hold",()=>Guards.Census(s,census with{OtherPendingEncumbrances=1}));
  Reject("database-cash-mismatch",()=>Guards.Census(s,census with{Cash=99999}));
  var q=new QualificationProof("UnusedGrant.FreshScopeQualification.v1",true,true,true,Guid.NewGuid(),"helper","module","economics","package");
  Program.RequireQualification(q,s,"helper","module","economics");
  Reject("no-fresh-qualification",()=>Program.RequireQualification(null,s,"helper","module","economics"));
  Reject("same-scope-is-not-separate-qualification",()=>Program.RequireQualification(q with{ScopeRunId=s.RunId},s,"helper","module","economics"));
  Reject("guard-tests-are-not-financial-qualification",()=>Program.RequireQualification(q with{ActualNormalRetirement=false},s,"helper","module","economics"));
  Reject("changed-normal-retirement-module",()=>Program.RequireQualification(q,s,"helper","changed","economics"));
  Reject("changed-helper-after-qualification",()=>Program.RequireQualification(q,s,"changed","module","economics"));
  Reject("changed-economics-after-qualification",()=>Program.RequireQualification(q,s,"helper","module","changed"));
  using(var current=System.Diagnostics.Process.GetCurrentProcess())
   Reject("physically-live-original-host",()=>Program.RequireOriginalProcessAbsent(new(current.Id,current.StartTime.ToUniversalTime().Ticks,"not-read-by-this-unit-test","not-read")));
  var pin=new Pin("not-opened","not-opened");
  var invocation=new Invocation(1,"Retained",s,"not-opened","not-opened","not-opened",pin,pin,pin,pin,pin,pin,"not-opened","not-opened");
  var database="ifm_ram_"+s.RunId.ToString("N");
  var dbInput=invocation with{ExpectedRole="ifm_bt_unit",DatabaseMarker="original|"+s.RunId.ToString("N")};
  Program.RequireDatabaseIdentity(dbInput,database,"ifm_bt_unit","owner",dbInput.DatabaseMarker);
  Reject("changed-original-database-marker",()=>Program.RequireDatabaseIdentity(dbInput,database,"ifm_bt_unit","owner","changed"));
  Reject("retained-null-marker-rejected",()=>Program.RequireDatabaseIdentity(dbInput with{DatabaseMarker=""},database,"ifm_bt_unit","owner",null));
  Reject("foreign-current-database-role",()=>Program.RequireDatabaseIdentity(dbInput,database,"foreign","owner",dbInput.DatabaseMarker));
  var qs=s with{RunId=Program.FreshQualificationRun};var qdb="ifm_ram_"+qs.RunId.ToString("N");
  var qi=invocation with{Mode="Qualification",Scope=qs,ExpectedRole=qdb,DatabaseMarker=""};
  Reject("qualification-owner-mismatch",()=>Program.RequireDatabaseIdentity(qi,qdb,qdb,"foreign",null));
  Reject("qualification-null-marker-unpinned",()=>Program.RequireDatabaseIdentity(qi,qdb,qdb,qdb,null));
  var identityPath=Path.Combine(Path.GetTempPath(),"ifm-unused-identity-"+Guid.NewGuid().ToString("N")+".json");
  try
  {
   var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Database=qdb,OwnerRole=qdb,DatabaseMarker=(string?)null,ScopeEpoch=qs.SourceEpoch,FinancialRevision=qs.FinancialRevision});
   File.WriteAllBytes(identityPath,bytes);var pinnedIdentity=qi with{DatabaseIdentity=new(identityPath,Program.Hash(bytes))};
   Program.RequireDatabaseIdentity(pinnedIdentity,qdb,qdb,qdb,null);
   Reject("qualification-unexpected-comment",()=>Program.RequireDatabaseIdentity(pinnedIdentity,qdb,qdb,qdb,"invented"));
   Reject("qualification-changed-source-identity",()=>Program.RequireDatabaseIdentity(pinnedIdentity with{Scope=qs with{SourceEpoch=Guid.NewGuid()}},qdb,qdb,qdb,null));
  }
  finally{File.Delete(identityPath);}
  var source=JsonSerializer.SerializeToElement(new{schema="Backtesting.ResidentDisplay.v1",runId=s.RunId,generation=s.Generation,sourceEpoch=s.SourceEpoch,
   runComplete=true,hasMore=false,totalRows=1,executionOutcome="Failed",rows=new[]{new{operators=Enumerable.Range(0,5).Select(_=>new{businessDecision="NotEligible"}).ToArray()}}});
  Program.RequireSource(invocation,source);
  Reject("foreign-original-source-proof",()=>Program.RequireSource(invocation with{Scope=s with{SourceEpoch=Guid.NewGuid()}},source));
  var approved=JsonSerializer.SerializeToElement(new{schema="Backtesting.ResidentDisplay.v1",runId=s.RunId,generation=s.Generation,sourceEpoch=s.SourceEpoch,
   runComplete=true,hasMore=false,totalRows=1,executionOutcome="Failed",rows=new[]{new{operators=Enumerable.Range(0,5).Select(_=>new{businessDecision="RiskApproved"}).ToArray()}}});
  Reject("approved-handoff-in-source-proof",()=>Program.RequireSource(invocation,approved));
  var observation=new EsDailyTradeExecutionChangedEvent{AggregateId=EsDailyTradeExecutionCommandState.SourceStream(s.Lane),OwnerGeneration=s.OwnerGeneration,
   Transition=EsDailyExecutionTransition.ExposureAdopted,Exposure=new(){SignedPosition=0,TradeId=0,ConfirmedCash=100000,CoverageComplete=true,BrokerOwnerEpoch=1}};
  Guards.ExecutionHistory(s,Enumerable.Repeat(observation,2729).ToArray());
  Reject("actual-nonempty-execution-proposal",()=>Guards.ExecutionHistory(s,[observation with{Proposal=new(){IntentId=Guid.NewGuid()}}]));
  Reject("actual-consumed-execution-hold",()=>Guards.ExecutionHistory(s,[observation with{IntentId=Guid.NewGuid(),Transition=EsDailyExecutionTransition.Reserved}]));
  Reject("foreign-execution-source-lane",()=>Guards.ExecutionHistory(s,[observation with{AggregateId="other-source"}]));
  Reject("nonzero-execution-exposure",()=>Guards.ExecutionHistory(s,[observation with{Exposure=observation.Exposure! with{SignedPosition=1}}]));
  Reject("pending-durable-financial-material",()=>Guards.Census(s,census with{DurableMaterial=1}));
  Reject("changed-financial-package",()=>Program.RequireQualification(q,s,"helper","module","economics","different-package"));
  Console.WriteLine(JsonSerializer.Serialize(new{Contract="UnusedGrant.GuardTests.v1",Passed=true,NegativeGuards=names.Count,Tests=names,
   FinancialActions=0,DatabaseConnections=0,LedgerFilesOpened=0,ActualNormalRetirement=false,FreshScopeQualificationRequired=true},Program.Json));return 0;
 }
}
