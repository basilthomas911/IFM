namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Receipt from the actual native market owner after its admitted input interval completes.</summary>
public sealed record ReplayNativeSessionCoverage(Guid RunId,long Generation,Guid WorkerGenerationId,string Contract,
    DateTimeOffset StartUtc,DateTimeOffset EndExclusiveUtc,long InputFrames,string DefinitionSha256,bool Completed);
