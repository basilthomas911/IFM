using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.FinancialPretradeInfrastructure;
/// <summary>Infrastructure allocation only. Actual financial startup permission belongs to FinancialPretradeAdmission.</summary>
public sealed record FinancialPretradeResourceProfile(SnapshotRuntimeProfileBinding Binding,string AccountAlias,decimal StartingCash)
{
 public string NatsUrl {get;init;}="nats://127.0.0.1:14222";
 public static string ValidateNatsUrl(string value)
 {
  if(!Uri.TryCreate(value,UriKind.Absolute,out var u)||u.Scheme!="nats"||!u.IsLoopback||u.Port is <1024 or >65535||u.UserInfo.Length!=0||u.Query.Length!=0||u.Fragment.Length!=0||u.AbsolutePath is not ("" or "/"))throw new InvalidDataException("PRETRADE.INFRA.LOOPBACK_NATS_URL_REQUIRED");
  return value.TrimEnd('/');
 }
 public static string? SelectEndpointProfile(int postgresPort,string natsUrl)
  =>postgresPort==TomasAI.IFM.Application.Backtesting.CaseBindings.DailyFileReplayEnvironmentProfile.PostgresPort&&ValidateNatsUrl(natsUrl)==TomasAI.IFM.Application.Backtesting.CaseBindings.DailyFileReplayEnvironmentProfile.NatsUrl?null:TomasAI.IFM.Application.Backtesting.CaseBindings.DailyFileReplayEnvironmentProfile.OwnedLoopbackProfileId;
 public const string ProfileId="FinancialPretradeQualification.v1";
 public void Validate()
 {
  _=ValidateNatsUrl(NatsUrl);
  if(Binding.Manifest.Profile!=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyProfile.ApplicationLifecycle||!Binding.Capability.AllowFinancialCommit||string.IsNullOrWhiteSpace(AccountAlias)||AccountAlias.Length>128||StartingCash<=0)
   throw new InvalidDataException("PRETRADE.INFRA.EXACT_OWNED_FINANCIAL_PROFILE_REQUIRED");
 }
}
