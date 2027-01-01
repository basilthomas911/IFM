using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>A stopped, clean, normal-API financial preparation; never a previous trading Run.</summary>
public sealed record BacktestingPreparedFinancialSeedReceipt(int Version,Guid ConfigurationId,string FinancialSetupKey,
 string PackageIdentity,DateOnly SessionDate,string AccountAlias,int PortfolioId,int FundId,int BookId,
 Guid DeploymentId,ParameterVersionRef Root,long AssignmentRevision,long FinancialRevision,decimal InitialCash,bool Clean)
{
 public void Require(BacktestingPreparedFinancialHostSetup setup)=>Require(setup,Guid.Empty);
 public void Require(BacktestingPreparedFinancialHostSetup setup,Guid freshRunId)
 {
  if(Version!=1||!Clean||ConfigurationId==Guid.Empty||ConfigurationId==freshRunId||DeploymentId==Guid.Empty||
   FinancialSetupKey!=FinancialSeedKey.Compute(setup)||PackageIdentity!=BacktestingPreparedFinancialAdmission.PackageIdentity()||
   SessionDate!=setup.Deployment.Request.SessionId.Date||AccountAlias!=setup.FinancialSettings.Account||
   PortfolioId!=setup.FinancialRecipe.PortfolioId||FundId!=setup.FinancialRecipe.FundId||BookId!=setup.FinancialRecipe.BookId||
   Root is null||Root.SetId!=ConfigurationId||Root.Version!=1||Root.ComponentCode!="strategy-workflow.es-daily-portfolio"||Root.PayloadSha256 is not{Length:64}||!Root.PayloadSha256.All(char.IsAsciiHexDigitLower)||
   AssignmentRevision<=0||FinancialRevision<=0||InitialCash!=setup.FinancialSettings.InitialCapitalUsd)
   throw new InvalidDataException("BACKTEST.FINANCIAL.CLEAN_SEED_BINDING_REQUIRED");
 }
}
/// <summary>Cold preparation identity. Contains no replay rows, payload hash, output paths, credentials or admission receipt.</summary>
public static class FinancialSeedKey
{
 public static string Compute(BacktestingPreparedFinancialHostSetup setup)
 {
  ArgumentNullException.ThrowIfNull(setup);
  var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Schema="Backtesting.CleanFinancialSeed.v1",PackageIdentity=BacktestingPreparedFinancialAdmission.PackageIdentity(),
   setup.FinancialSettings,Recipe=setup.FinancialRecipe with{BaselineIdentity=Guid.Empty},
   setup.Deployment,setup.Instrument,setup.Definitions,setup.Funding,
   // Session/config/schema inputs change the seed; market payload selection does not.
   Configuration=setup.ConfigurationTemplates.Where(p=>p.Key.StartsWith("AppSettings:",StringComparison.Ordinal)||
    p.Key.StartsWith("TradeBroker:",StringComparison.Ordinal)).OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray()});
  return Convert.ToHexStringLower(SHA256.HashData(bytes));
 }
}
