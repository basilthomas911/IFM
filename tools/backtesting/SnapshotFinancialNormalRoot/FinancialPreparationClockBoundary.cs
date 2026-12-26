using TomasAI.IFM.Application.Backtesting.Replay;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialPreparationClockBoundary(long OriginalRawNanoseconds,long LogicalUtcNanoseconds,string Policy)
{
 public static FinancialPreparationClockBoundary FromOriginal(long raw)
 {if(raw<=0)throw new InvalidDataException("FINANCIAL.PREPARATION.ORIGINAL_CLOCK_CUT_REQUIRED");var utc=ReplayInputMerge.ClockInstant(raw);var logical=checked((utc.UtcTicks-DateTime.UnixEpoch.Ticks)*100);if(logical<raw||logical-raw>99)throw new InvalidDataException("FINANCIAL.PREPARATION.EXACT_TIM03_MAPPING_REQUIRED");return new(raw,logical,"TIM03.OriginalNsToDateTimeCeil100ns.v1");}
}
