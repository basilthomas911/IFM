using TomasAI.IFM.Application.Backtesting.Control;

internal static class BacktestingHostProfile
{
    internal const string Resident = "ResidentInMemory";
    internal const string Legacy = "LegacyWorker";
    internal static bool IsResident(BacktestingHostOptions options) => options.ExecutionProfile == Resident;
    internal static void Validate(BacktestingHostOptions options)
    {
        if (options.ExecutionProfile is not (Legacy or Resident)
            || (IsResident(options) ? options.Version != 2 : options.Version != 1)
            || options.Port is < 1024 or > 65535 || options.WorkerStopTimeout <= TimeSpan.Zero
            || options.WorkerStopTimeout > TimeSpan.FromMinutes(4))
            throw new InvalidDataException("BACKTEST.HOST.CONFIGURATION_INVALID");
        var common = new[] { options.Workspace, options.StateRoot, options.OwnershipDirectory, options.ControlTokenPath }
            .Concat(IsResident(options) ? options.LegacyDevelopmentSessions ?? [] : []);
        var legacy = IsResident(options) ? Array.Empty<string>() : new[] { options.CredentialsPath,
            options.InfrastructureEvidencePath, options.InputsPath, options.WorkerExecutablePath,
            options.PythonExecutablePath, options.ResourceScriptPath }.Concat(options.LegacyDevelopmentSessions
                ?? throw new InvalidDataException("BACKTEST.HOST.CONFIGURATION_INVALID")).ToArray();
        foreach (var path in common.Concat(legacy))
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new InvalidDataException("BACKTEST.HOST.ABSOLUTE_PATH_REQUIRED");
        if (!IsResident(options) && (options.WorkerReadinessTimeout <= TimeSpan.Zero || options.WorkerReadinessTimeout > TimeSpan.FromHours(2)))
            throw new InvalidDataException("BACKTEST.HOST.CONFIGURATION_INVALID");
        if ((!IsResident(options) && options.WorkerAssemblyPath is { } assembly && !Path.IsPathFullyQualified(assembly))
            || options.UiExecutablePath is { } ui && !Path.IsPathFullyQualified(ui)
            || options.UiWorkingDirectory is { } working && !Path.IsPathFullyQualified(working))
            throw new InvalidDataException("BACKTEST.HOST.ABSOLUTE_PATH_REQUIRED");
        if (!IsResident(options) && (options.PreparedStoreConnectionEnvironmentVariable is not null || options.PreparedImports is { Length: > 0 }))
            throw new InvalidDataException("BACKTEST.HOST.RESIDENT_STORE_PROFILE_REQUIRED");
        if (options.PreparedStoreConnectionEnvironmentVariable is { } variable
            && (variable.Length is < 5 or > 128 || !variable.StartsWith("IFM_", StringComparison.Ordinal)
                || variable.Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))
                || !BacktestingChildEnvironment.IsSensitive(variable)))
            throw new InvalidDataException("BACKTEST.HOST.STORE_ENVIRONMENT_NAME_INVALID");
        if (options.PreparedImports is { } imports)
        {
            if (imports.Any(x => x is null || string.IsNullOrEmpty(x.Id) || x.Id.Length > 128 || x.Id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                    || string.IsNullOrEmpty(x.PayloadPath) || !Path.IsPathFullyQualified(x.PayloadPath) || x.Bytes is < 1 or > BacktestingPreparedLimits.MaximumSupportedPreparedBytes
                    || x.Sha256 is null || x.Sha256.Length != 64 || x.Sha256.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f')))
                || imports.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != imports.Length)
                throw new InvalidDataException("BACKTEST.HOST.TRUSTED_IMPORT_INVALID");
        }
        if (IsResident(options)) RequireResidentStateRoot(options.StateRoot);
        else if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.StateRoot)), "E:\\IFM\\Backtesting", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.HOST.STATE_ROOT_NOT_APPROVED");
        var ownership = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "StackOwnership");
        if (!string.Equals(Path.GetFullPath(options.OwnershipDirectory), Path.GetFullPath(ownership), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.HOST.SHARED_OWNERSHIP_REQUIRED");
    }

    // A resident qualification owns its own directory; it must not replace the
    // existing application's discovery/results. No link or lexical traversal
    // may redirect that directory outside the already approved state tree.
    internal static void RequireResidentStateRoot(string value)
    {
        const string approved = @"E:\IFM\Backtesting";
        if (value.Split(['\\','/'], StringSplitOptions.RemoveEmptyEntries).Any(p => p is "." or ".."))
            throw new InvalidDataException("BACKTEST.HOST.STATE_ROOT_NOT_APPROVED");
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        if (!path.Equals(approved,StringComparison.OrdinalIgnoreCase) && !path.StartsWith(approved+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.HOST.STATE_ROOT_NOT_APPROVED");
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("BACKTEST.HOST.STATE_ROOT_REPARSE_NOT_ALLOWED");
    }
}
