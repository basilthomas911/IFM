using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;

namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared;

/// <summary>Identifies an exact, retained replay calibration input. Absence of
/// this optional authority means ordinary business input, never calibration.</summary>
public interface IEsDailyCalibrationSourceClassifier
{
    bool IsCalibration(GenerateFuturesItiSignalCommand source);
}
