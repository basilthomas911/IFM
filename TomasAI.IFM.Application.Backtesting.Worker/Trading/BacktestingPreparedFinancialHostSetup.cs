using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.MarketData.Definitions;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Backend-owned saved authoring only. No grant, fill, publication receipt or Run authority is saved here.</summary>
public sealed record BacktestingPreparedFinancialHostSetup(string Workspace,string MutableRoot,
    Dictionary<string,string?> ConfigurationTemplates,BacktestingNormalFinancialSettings FinancialSettings,
    ReplayPortfolioFinancialBaselineRecipe FinancialRecipe,BacktestingPreparedDeploymentInput Deployment,
    ReplayContractBinding Instrument,ExactInstrumentDefinition[] Definitions,EsDailyBoundFundingRecipe Funding,
    BacktestingResidentFinancialSourceSettings SourceLimits,int MaximumRetainedObservations,
    int MaximumPreparedSubmissions,long MaximumPreparedSubmissionBytes,
    string RecoveryQualificationPath,string RecoveryQualificationSha256)
{
    public void Validate()
    {
        if(!Path.IsPathFullyQualified(Workspace)||!Path.IsPathFullyQualified(MutableRoot)||
            ConfigurationTemplates is null||FinancialSettings is null||FinancialRecipe is null||Deployment is null||
            Deployment.Request is null||Deployment.Guard is null||Deployment.StopRiskPolicy is null||Instrument is null||SourceLimits is null||
            Deployment.Request.PreparedConfiguration is not null||Definitions is not{Length:>0 and <=4096}||Funding is null||
            MaximumRetainedObservations is <2 or >1000000||MaximumPreparedSubmissions is <1 or >4096||
            MaximumPreparedSubmissionBytes<=0||!Path.IsPathFullyQualified(RecoveryQualificationPath)||
            RecoveryQualificationSha256 is not{Length:64}||!RecoveryQualificationSha256.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("BACKTEST.FINANCIAL.SAVED_NORMAL_SETUP_REQUIRED");
        FinancialRecipe.Validate();Deployment.StopRiskPolicy.Validate();
        FinancialSettings.ValidateResearchCosts(Deployment.Request.SessionId.Date);
        if(FinancialSettings.ResearchSessionDate is{} researchDate &&
           (Deployment.StopRiskPolicy.RoundTripCommissionUsd!=2m*TomasAI.IFM.Framework.TradeBroker.Contracts.ResearchIbkrCostProfile.FeePerSide(researchDate)||
            Deployment.StopRiskPolicy.ExecutionAllowanceTicks!=2))
            throw new InvalidDataException("BACKTEST.FINANCIAL.RESEARCH_IBKR_RISK_COST_BINDING_MISMATCH");
        if(FinancialSettings.InitialCapitalUsd<=0||FinancialSettings.CommissionPerContractSideUsd<0||FinancialSettings.MaximumQuoteAge<=TimeSpan.Zero||
            SourceLimits.MaximumSourceFrames is <1 or >1000000||SourceLimits.MaximumTimerCallbacks is <1 or >BacktestingResidentFinancialSourceSettings.MaximumPreparedRamTimerCallbacks||
            SourceLimits.MaximumEvidenceBytes is <1024 or >33554432||string.IsNullOrWhiteSpace(SourceLimits.SnapshotNamespace)||
            Deployment.Request.Strategies.Length!=4||!EsDailyExecutionProfileModel.SupportedContractCap(Deployment.Request.Portfolio)||
            Deployment.Request.Portfolio.Environment!=TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator)
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXPLICIT_BOUNDED_FUTURES_SETUP_REQUIRED");
        var capitalVersion=Deployment.Request.Portfolio.ContractCapitalPolicyVersion;
        if(capitalVersion!=FinancialSettings.CapitalPolicyVersion||capitalVersion!=FinancialRecipe.CapitalPolicyVersion||
            FinancialRecipe.FuturesCashPolicy!=FinancialSettings.FuturesCashPolicy||
            FinancialRecipe.Limits.MaximumContracts!=Deployment.Request.Portfolio.MaximumContracts||
            Funding.Recipe.RecipeId!=(capitalVersion is null?EsDailyFundingRecipeContract.PolicyId:EsDailyFundingRecipeContract.StoneXPolicyId))
            throw new InvalidDataException("BACKTEST.FINANCIAL.CAPITAL_POLICY_BINDING_MISMATCH");
        if(capitalVersion==EsDailyCapitalPolicy.StoneXVersion&&
            (FinancialSettings.FuturesCashPolicy!=FuturesCashAccountingPolicy.IntradayEsVariationMargin||
             FinancialSettings.CommissionPerContractSideUsd!=2.19m||FinancialSettings.IntradayFuturesMarginPerContractUsd!=1450m||FinancialSettings.SlippageTicks!=1))
            throw new InvalidDataException("BACKTEST.FINANCIAL.STONEX_PROFILE_MISMATCH");
        bool FundingAmount(EsDailyNumber number,decimal expected)=>number is{NumericType:EsDailyNumericType.Decimal,Unit:"USD/contract",BitsHex:null}&&
            decimal.TryParse(number.ExactText,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)&&amount==expected;
        if(!FundingAmount(Funding.Recipe.MinimumMarginPerContract,capitalVersion is null?25000m:1450m)||
            !FundingAmount(Funding.Recipe.RequiredCapitalPerContract,capitalVersion is null?50000m:EsDailyFundingRecipeContract.StoneXRequiredCapital))
            throw new InvalidDataException("BACKTEST.FINANCIAL.FUNDING_AMOUNTS_MISMATCH");
        if(!ConfigurationTemplates.TryGetValue("Storage:PostgresConnection",out var connection)||connection?.Contains("{RunId}",StringComparison.Ordinal)!=true||
            !ConfigurationTemplates.TryGetValue("Nats:Username",out var user)||user?.Contains("{RunId}",StringComparison.Ordinal)!=true||
            !ConfigurationTemplates.TryGetValue("Nats:Password",out var password)||string.IsNullOrWhiteSpace(password))
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXPLICIT_RUN_ISOLATED_TARGET_TEMPLATES_REQUIRED");
        TomasAI.IFM.Application.Backtesting.Messaging.BacktestingNatsOptions.RequireDedicatedUrl(ConfigurationTemplates.GetValueOrDefault("IFM_TEST_NATS_URL"));
    }
    public Dictionary<string,string?> Configuration(Guid runId)
    {
        Validate();if(runId==Guid.Empty)throw new ArgumentException("Fresh Run required.");
        var values=ConfigurationTemplates.ToDictionary(p=>p.Key,p=>p.Value?.Replace("{RunId}",runId.ToString("N"),StringComparison.Ordinal));
        var db=new NpgsqlConnectionStringBuilder(values["Storage:PostgresConnection"]);
        if(db.Database is null||!db.Database.Contains(runId.ToString("N"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.FINANCIAL.FRESH_DATABASE_TARGET_REQUIRED");
        return values;
    }
}

public sealed record BacktestingPreparedFinancialAdmissionReceipt(string Gate,bool Qualified,string PackageIdentity,EsDailyRamSourceKind SourceKind);
/// <summary>Ordinary application admission, never a client-requested qualification-setup bypass.</summary>
public static class BacktestingPreparedFinancialAdmission
{
    public const string ModuleIdentityContract="IFM.PreparedFinancialAdmission.Modules.v2";
    static readonly Lazy<string> currentPackage=new(ComputePackageIdentity);
    public static string PackageIdentity()=>currentPackage.Value;
    /// <summary>Canonical financial roster for cold package/receipt tooling, never per signal.</summary>
    public static string[] PackageModuleNames()=>PackageAssemblies().Select(a=>a.GetName().Name!)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    static System.Reflection.Assembly[] PackageAssemblies()=>
        [typeof(BacktestingPreparedFinancialAdmission).Assembly,typeof(EsDailyRamSource).Assembly,
         typeof(TomasAI.IFM.Domain.Portfolio.Shared.Financial.LedgerPostingRequest).Assembly,
         typeof(TomasAI.IFM.Framework.Serialization.PreserveArrayShapeFormatter<>).Assembly,
         typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyMonitoring).Assembly,
         typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailyTradeExecutionCommandActor).Assembly,
         typeof(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentStore).Assembly,
         typeof(NATS.Client.Core.NatsConnection).Assembly,
         typeof(TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine.EmulatorLedger).Assembly,
         typeof(TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction).Assembly,
         typeof(TomasAI.IFM.Framework.Storage.Postgres.PostgresObjectDataRepositoryConnection).Assembly,
         typeof(TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager).Assembly,
         typeof(NATS.Client.JetStream.NatsJSContext).Assembly,
         typeof(TomasAI.IFM.Application.Backtesting.Replay.ResidentReplayRunRouter).Assembly,
         typeof(TomasAI.IFM.Application.EventModelActor.BlockingSpscRingBuffer<>).Assembly,
         typeof(TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec).Assembly,
         typeof(TomasAI.IFM.Application.EventSourcing.Command.CommandAuditCoordinator).Assembly,
         typeof(TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayIndependentRunSource).Assembly,
         typeof(TomasAI.IFM.Application.EventProjector.EsDailySnapshotAuditProjectionDescriptors).Assembly];
    static string ComputePackageIdentity()
    {
        var paths=PackageAssemblies().Distinct().OrderBy(a=>a.GetName().Name,StringComparer.OrdinalIgnoreCase).Select(a=>a.Location);
        var hashes=paths.Select(p=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p))));
        return Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|",hashes))));
    }
    public static async ValueTask RequireAsync(BacktestingPreparedFinancialHostSetup setup,bool executionReleased,CancellationToken token)
    {
        if(!executionReleased)throw new BacktestingControlFailure(503,"BACKTEST.FINANCIAL.EXECUTION_NOT_RELEASED");
        setup.Validate();var info=new FileInfo(setup.RecoveryQualificationPath);
        if(!info.Exists||info.Length is <1 or >1048576)throw new BacktestingControlFailure(503,"BACKTEST.FINANCIAL.CURRENT_RAM_RECOVERY_QUALIFICATION_REQUIRED");
        var bytes=await File.ReadAllBytesAsync(info.FullName,token).ConfigureAwait(false);
        if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=setup.RecoveryQualificationSha256)
            throw new BacktestingControlFailure(503,"BACKTEST.FINANCIAL.RECOVERY_RECEIPT_CHANGED");
        var receipt=JsonSerializer.Deserialize<BacktestingPreparedFinancialAdmissionReceipt>(bytes);
        RequireReceipt(receipt,PackageIdentity());
    }
    public static void RequireReceipt(BacktestingPreparedFinancialAdmissionReceipt? receipt,string actualPackageIdentity)
    {
        if(receipt is not{Gate:"IN05-S.Q",Qualified:true,SourceKind:EsDailyRamSourceKind.PreparedHistorical}||
            string.IsNullOrWhiteSpace(actualPackageIdentity)||receipt.PackageIdentity!=actualPackageIdentity)
            throw new BacktestingControlFailure(503,"BACKTEST.FINANCIAL.CURRENT_RAM_RECOVERY_QUALIFICATION_REQUIRED");
    }
}
