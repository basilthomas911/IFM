using Ifm.SnapshotPreparedHistoryNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
public sealed class PreparationDiagnosticTests
{
 [Fact]public void Genuine_generic_logging_records_actual_first_exception_and_bounded_normal_warning()
 {
  var capture=new PreparedRootDiagnostics(NullLogger.Instance);var services=new ServiceCollection();services.AddLogging(b=>b.AddProvider(capture));using var provider=services.BuildServiceProvider();var logger=provider.GetRequiredService<ILogger<PreparationDiagnosticTests>>();try{throw new InvalidOperationException("Controlled.Password=do-not-emit;failure");}catch(Exception error){logger.LogError(error,"Actual logger contract {Stage}","ControlledStage");}
  var actual=capture.Capture();Assert.Equal(1,actual.Seen);Assert.NotNull(actual.FirstFault);Assert.Equal(typeof(PreparationDiagnosticTests).FullName,actual.FirstFault.Category);Assert.Contains(nameof(InvalidOperationException),actual.FirstFault.ExceptionType);Assert.DoesNotContain("do-not-emit",System.Text.Json.JsonSerializer.Serialize(actual));Assert.Contains(nameof(Genuine_generic_logging_records_actual_first_exception_and_bounded_normal_warning),actual.FirstFault.ExceptionStack);
 }
 [Fact]public void Diagnostic_overflow_stays_bounded_and_retains_first_fault_after_earlier_warnings()
 {
  var capture=new PreparedRootDiagnostics(NullLogger.Instance);var logger=capture.CreateLogger("Controlled");for(var i=0;i<100;i++)logger.LogWarning("{Message}",new string('x',8000));logger.LogError(new IOException("ControlledFirstFault"),"after warnings");var actual=capture.Capture();Assert.True(actual.Dropped>0);Assert.InRange(actual.Records.Length,1,64);Assert.InRange(actual.RetainedBytes,1,262144);Assert.NotNull(actual.FirstFault);Assert.Equal(typeof(IOException).FullName,actual.FirstFault.ExceptionType);
 }
}
