using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotRamQualificationRunner;
public sealed record RamQualificationInvocation(int Version,string Mode,Guid RunId,long Generation,Guid SourceEpoch,
 Guid PreparedSessionId,WorkerPinnedFile PreparedPayload,WorkerPinnedFile PreparedConfiguration,WorkerPinnedFile FinancialSetup,
 WorkerPinnedFile AccessPolicy,string OutputDirectory,int MaximumSeconds,BacktestingPreparedRamRecoverySetupCut? Cut=null,
 WorkerPinnedFile? OriginalSetupExport=null,WorkerPinnedFile? PhysicalExclusion=null,RamNatsAuditProfile? NatsAuditProfile=null);
public sealed record RamSetupExport(string Contract,Guid OriginalRunId,long OriginalGeneration,Guid SourceEpoch,Guid PreparedSessionId,
 BacktestingPreparedRamRecoverySetupCut Cut,long LastSourceOrdinal,DateTime BusinessUtc,EsDailyRamSourceIdentity Source,
 int PortfolioId,int FundId,int BookId,string Account,string ContractId,Guid GrantId,Guid OwnerGeneration,string Lane,
 long OriginalBrokerOwnerEpoch,long BrokerCommitRevision,Guid OpeningOperationId,Guid OpeningDecisionId,int OpeningOrderId,int TradeId,
 Guid CloseDecisionId,WorkerPinnedFile OriginalLedger,WorkerPinnedFile OriginalGrant,WorkerPinnedFile OriginalProfile,
 WorkerPinnedFile OriginalReservation,WorkerPinnedFile OriginalCheckpoint,WorkerPinnedFile OriginalClose,
 WorkerPinnedFile PrivateConfiguration,WorkerPinnedFile ActualSettings,string LiveLedgerPath,
 WorkerProcessIdentity OriginalSubmitter,WorkerPinnedFile PreparedPayload,string CurrentPackageIdentity);

public sealed record RamNatsAuditProfile(string ServerId,string Principal,string Account,string InboxPrefix)
{public string? Endpoint{get;init;}}
