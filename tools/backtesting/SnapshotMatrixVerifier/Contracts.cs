using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier;
public sealed record ExpectedOperator(EsDailyOperator Operator,EsDailyExecutionStatus ExecutionStatus,EsDailyBusinessDecision Decision,string ReasonCode);
public sealed record ExpectedTarget(EsDailyStrategyCode Target,ExpectedOperator[] Operators);
public sealed record ExpectedConsumption(EsDailyStrategyCode Target,string Disposition,string OpportunityAlias);
public sealed record ExpectedResolution(string OutcomeCode,EsDailyStrategyCode[] Eligible,EsDailyStrategyCode[] Unknown,EsDailyStrategyCode[] FinalSelected,ExpectedConsumption[] Consumption);
public sealed record ExpectedGroup(string GroupId,ExpectedTarget[] Targets,ExpectedResolution Resolution);
public sealed record ExpectedPrepared(string GroupId,EsDailyStrategyCode Target,int Direction,int Units,decimal BrokerLimit);
public sealed record MatrixExpected(string Schema,string CaseSha256,ExpectedGroup[] Groups,ExpectedPrepared[] Prepared,string Scope);
public sealed record MatrixVerificationInput(EsDailySnapshotCase Case,string CaseSha256,MatrixExpected Expected,PrivateSnapshotObservationResult Baseline,PrivateSnapshotObservationResult Actual,CaseNonFinancialEffectProof Effect,JsonObject WorkerExit,JsonObject Physical,JsonObject Controller,JsonObject ProcessExit,JsonObject Scenario,JsonObject Deliveries,byte[][] PreparedEnvelopes,MatrixBoundaryInput? Boundary=null);
public sealed record MatrixVerificationReport(string Schema,bool DecisionMatrixAccepted,string[] Failures,int Groups,int Targets,int OperatorRecords,string FinancialLifecycle,string ExpectedDataFlow);

public sealed record MatrixBoundaryInput(JsonObject Oracle,JsonObject Coverage);
