using Microsoft.Extensions.Configuration;
namespace Ifm.SnapshotNormalQualification;
public static class NormalAuditComponentConfiguration
{
 public static void ApplyProviders(ConfigurationManager configuration,NormalAuditExternalProviders providers)
 {
  if(providers!=new NormalAuditExternalProviders(false))throw new InvalidDataException("NORMAL.AUDIT.EXTERNAL_PROVIDERS_MUST_BE_DISABLED");
  configuration["AppSettings:Fmp:Enabled"]="false";
 }
}
