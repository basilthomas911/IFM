using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
namespace Ifm.SnapshotNativeJournalRoot;
/// <summary>The same existing replay-only override used by normal ReplayApplicationHost.
/// Does not alter development defaults, persistence algorithms, payloads or acknowledgements.</summary>
public static class NativeJournalReplayAuditConfiguration
{
 public const string Key="CommandAuditPersistence:DrainOnlyAvailableCommands";
 public static void Apply(ConfigurationManager controlledSourceConfiguration)
 {
  controlledSourceConfiguration[Key]="true";
  var actual=controlledSourceConfiguration.GetSection("CommandAuditPersistence").Get<CommandAuditPersistenceOptions>()!.Validate();
  if(!actual.DrainOnlyAvailableCommands)throw new InvalidOperationException("NATIVE.JOURNAL.REPLAY_AUDIT_OVERRIDE_NOT_EFFECTIVE");
 }
}
