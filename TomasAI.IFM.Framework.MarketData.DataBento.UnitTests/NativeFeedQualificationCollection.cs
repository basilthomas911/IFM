namespace TomasAI.IFM.Framework.MarketData.DataBento.UnitTests;

// Allocation/latency measurements must not share process-wide runtime warmup
// and native lifecycle transitions with concurrently executing test collections.
[CollectionDefinition("Native feed qualification", DisableParallelization = true)]
public sealed class NativeFeedQualificationCollection;
