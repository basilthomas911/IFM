using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Actual generic infrastructure errors go to the existing bounded child stderr capture.
/// Logging never acknowledges a message or changes any readiness/financial condition.</summary>
internal static class FinancialStartupErrorLogging
{
 internal static void Install(IServiceCollection services)
 {
  services.AddLogging(logging=>logging.SetMinimumLevel(LogLevel.Error).AddSimpleConsole(options=>
  {
   options.SingleLine=true;options.IncludeScopes=false;options.UseUtcTimestamp=true;options.TimestampFormat="yyyy-MM-ddTHH:mm:ss.fffZ ";
  }));
  services.Configure<ConsoleLoggerOptions>(options=>
  {
   options.LogToStandardErrorThreshold=LogLevel.Error;options.MaxQueueLength=32;options.QueueFullMode=ConsoleLoggerQueueFullMode.DropWrite;
  });
 }
}
