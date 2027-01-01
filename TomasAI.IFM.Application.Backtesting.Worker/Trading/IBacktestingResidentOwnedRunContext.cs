namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Run ownership without creating a source frame or selecting a latest Run.</summary>
public interface IBacktestingResidentOwnedRunContext
{
    IDisposable? EnterRunContext();
}
