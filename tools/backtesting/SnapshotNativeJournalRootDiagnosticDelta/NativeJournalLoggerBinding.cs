using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
namespace Ifm.SnapshotNativeJournalRoot;
/// <summary>The actual NatsActorConsumer requests ILogger, not ILogger&lt;T&gt;.</summary>
public static class NativeJournalLoggerBinding
{
 public static void Install(IServiceCollection services,ILogger originalCallerLogger)
 {
  ArgumentNullException.ThrowIfNull(services);ArgumentNullException.ThrowIfNull(originalCallerLogger);
  services.RemoveAll<ILogger>();services.AddSingleton(originalCallerLogger);
 }
}
