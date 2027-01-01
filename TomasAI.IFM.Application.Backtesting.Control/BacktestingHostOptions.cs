namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Backend-owned launch configuration. Fees, slippage and latency are
/// resolved from each explicitly selected immutable preset, not numeric host defaults.</summary>
public sealed record BacktestingHostOptions(int Version, string Workspace, string StateRoot, string OwnershipDirectory,
    string CredentialsPath, string InfrastructureEvidencePath, string InputsPath, string WorkerExecutablePath,
    string? WorkerAssemblyPath, string PythonExecutablePath, string ResourceScriptPath, string ControlTokenPath,
    int Port, string[] LegacyDevelopmentSessions, TimeSpan WorkerReadinessTimeout, TimeSpan WorkerStopTimeout,
    string? UiExecutablePath = null, string? UiWorkingDirectory = null,
    string ExecutionProfile = "LegacyWorker", string? PreparedStoreConnectionEnvironmentVariable = null,
    BacktestingPreparedTrustedImport[]? PreparedImports = null,
    string? FinancialSetupPath = null,bool FinancialExecutionReleased = false,string? FinancialResourcesPath = null);
