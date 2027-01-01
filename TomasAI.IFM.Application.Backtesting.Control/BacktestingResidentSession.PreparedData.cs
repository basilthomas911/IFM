namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
 // Loading data is deliberately distinct from installing an actual workflow runner.
 internal void StagePreparedData(BacktestingResidentPreparedBinding prepared,IBacktestingResidentRunner? preparedRunner=null,string? unavailableReason=null,bool replaceRunner=false)
 {lock(gate){RequireOpen();if(!maintenance||Busy)throw Failure(409,"BACKTEST.RESIDENT.CONFIGURATION_LEASE_REQUIRED");if(replaceRunner||binding?.PreparedSessionId!=prepared.PreparedSessionId)runner=preparedRunner;runnerUnavailableReason=runner is null?unavailableReason??"BACKTEST.RESIDENT.RUNNER_NOT_BOUND":null;binding=prepared;}}
 internal void ClearPreparedData()
 {lock(gate){if(!maintenance||Busy)throw Failure(409,"BACKTEST.RESIDENT.CONFIGURATION_LEASE_REQUIRED");binding=null;runner=null;runnerUnavailableReason=null;}}
}
