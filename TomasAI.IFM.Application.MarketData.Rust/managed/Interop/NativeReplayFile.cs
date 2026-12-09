using System.Runtime.InteropServices;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.MarketData.Rust.Interop;

internal sealed partial class NativeMarketDataLibrary
{
    readonly Lazy<ReplayFileApi> replayFile;
    internal ReplayFileApi ReplayFile => replayFile.Value;

    internal sealed class ReplayFileApi
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal unsafe delegate int RecordsCall(ulong handle, ulong operation, ReplayMarketFrame* output, uint capacity, out uint count, out uint ended);
        internal readonly HistoryRangeCall Open;
        internal readonly RecordsCall Records;
        internal unsafe ReplayFileApi(nint module)
        {
            if (Marshal.SizeOf<ReplayMarketFrame>() != 136) throw new InvalidDataException("Replay source frame ABI layout mismatch.");
            T Bind<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module, name));
            Open = Bind<HistoryRangeCall>("ifm_market_data_replay_file_open_v1");
            Records = Bind<RecordsCall>("ifm_market_data_replay_file_records_v1");
        }
    }
}
