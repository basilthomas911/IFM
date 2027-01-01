namespace TomasAI.IFM.Application.Backtesting.UnitTests;

// The native DLL owns process-wide API clock/reference configuration. Component owners must not race it.
[CollectionDefinition("Native options component",DisableParallelization=true)]
public sealed class NativeOptionsComponentCollection;
