namespace TomasAI.IFM.Framework.Storage;

/// <summary>Nonsecret identity resolved through the same environment boundary as the database provider.</summary>
public sealed record DatabaseCredentialIdentity(string RuntimeEnvironment, string UserId)
{
    /// <summary>Reads the PostgreSQL profile and principal without exposing its password.</summary>
    public static DatabaseCredentialIdentity Postgres(Func<string, string?>? environment = null)
    {
        environment ??= System.Environment.GetEnvironmentVariable;
        var runtime = DatabaseCredentialResolver.ResolveRuntimeEnvironment(environment("DOTNET_ENVIRONMENT"), environment("ASPNETCORE_ENVIRONMENT"));
        var credentials = DatabaseCredentialResolver.Resolve(DatabaseProvider.Postgres, environment);
        return new(runtime.ToString(), credentials.UserId);
    }
}
