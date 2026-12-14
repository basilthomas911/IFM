using Microsoft.Extensions.Logging;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

internal static partial class EsDailyExecutionDiagnosticLog
{
    [LoggerMessage(34901, LogLevel.Error, "Component=EsDailyExecution Method=Process Outcome=Failed CommandId={CommandId} IntentId={IntentId} Category={Category}")]
    internal static partial void Failed(ILogger logger, Exception exception, Guid commandId, Guid intentId, string category);
}
