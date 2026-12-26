using Ifm.SnapshotPreparationController;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class JoinedChildObservationTests
{
 [Fact]public void Real_still_live_process_cannot_be_presented_as_joined(){var actual=WorkerV2Files.CurrentProcess();Assert.Throws<InvalidDataException>(()=>PreparationAdministrativeObserver.RequireOriginalChildAbsent(actual));}
 [Fact]public void OS_observed_absence_of_exact_original_pid_can_be_recorded(){var shape=WorkerV2Files.CurrentProcess();PreparationAdministrativeObserver.RequireOriginalChildAbsent(shape with{ProcessId=int.MaxValue});}
 [Fact]public void Missing_original_image_identity_is_not_join_evidence(){var shape=WorkerV2Files.CurrentProcess();Assert.Throws<InvalidDataException>(()=>PreparationAdministrativeObserver.RequireOriginalChildAbsent(shape with{ProcessId=0}));Assert.Throws<InvalidDataException>(()=>PreparationAdministrativeObserver.RequireOriginalChildAbsent(shape with{ExecutableSha256=""}));}
}
