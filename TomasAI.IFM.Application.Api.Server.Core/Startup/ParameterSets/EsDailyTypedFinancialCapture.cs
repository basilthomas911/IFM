using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Two immutable references selected together. No read retry, I/O or serialization.</summary>
public readonly record struct EsDailyTypedFinancialCapture(
    EsDailySnapshotAuxiliaryPublication AuthorityPublication, EsDailyWaveFinancialInput PositionInput);
