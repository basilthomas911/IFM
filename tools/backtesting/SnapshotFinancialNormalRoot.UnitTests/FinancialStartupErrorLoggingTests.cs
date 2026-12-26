using Ifm.SnapshotFinancialNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
[CollectionDefinition("ActualStartupConsole",DisableParallelization=true)]public sealed class ActualStartupConsoleCollection{}
[Collection("ActualStartupConsole")]
public sealed class FinancialStartupErrorLoggingTests
{
 [Fact] public void Actual_generic_transport_logger_writes_exception_to_stderr_and_disposal_flushes_without_hosting()
 {
  var prior=Console.Error;using var captured=new StringWriter();Console.SetError(captured);
  try
  {
   var services=new ServiceCollection();FinancialStartupErrorLogging.Install(services);
   services.AddSingleton<ILogger>(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);services.AddLogging();
   using(var provider=services.BuildServiceProvider())
   {
    var options=provider.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value;Assert.Equal(LogLevel.Error,options.LogToStandardErrorThreshold);Assert.Equal(32,options.MaxQueueLength);Assert.Equal(ConsoleLoggerQueueFullMode.DropWrite,options.QueueFullMode);
    var logger=provider.GetRequiredService<ILogger<TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsJetStreamActorConsumer>>();
    Assert.False(logger.IsEnabled(LogLevel.Warning));Assert.True(logger.IsEnabled(LogLevel.Error));
    logger.LogWarning("Controlled warning must remain filtered");logger.LogError(new IOException("Controlled original ingress exception"),"Controlled actual consumer error");
   }
   var actual=captured.ToString();Assert.Contains("Controlled actual consumer error",actual);Assert.Contains("Controlled original ingress exception",actual);Assert.Contains("NatsJetStreamActorConsumer",actual);Assert.DoesNotContain("Controlled warning must remain filtered",actual);
  }
  finally{Console.SetError(prior);}
 }
}
