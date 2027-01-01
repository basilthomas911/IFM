using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>One immutable decoded saved session; no service, mutable case state or live financial identity.</summary>
public sealed record BacktestingPreparedResidentContext(Guid PreparedSessionId,Guid ProfileId,long Revision,DateOnly SessionDate,string PayloadSha256,BacktestingPreparedSessionPayload Payload,long InputBytes,BacktestingPreparedRangeDefinition? Definition=null);
public sealed record BacktestingPreparedResidentStatus(string State,string? UnavailableReason,long? SelectionVersion,Guid? ProfileId,long? Revision,DateOnly? SessionDate,ImmutableArray<string> SelectedStrategies,bool DataLoaded,bool RunnerAvailable,ImmutableArray<string> SavedSelectedStrategies=default);
