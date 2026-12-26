using System.Data.Common;
using System.Globalization;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

/// <summary>Checks an actual named setting before normal context construction. It is not a SQL-command/network interceptor.</summary>
public sealed class CaseAccessPostgresSettings(CaseAccessSession access,string expectedDatabase,string expectedPrincipal)
{
    public void Require(string provider,string connectionString,string currentCredentialPrincipal)
    {
        if(provider!="System.Data.Postgres"||currentCredentialPrincipal!=expectedPrincipal)throw access.Reject("postgres-application",connectionString,"Connect","ACCESS.POSTGRES.PROVIDER_OR_PRINCIPAL");
        string host,database;int port;
        try
        {
            var settings=new DbConnectionStringBuilder{ConnectionString=connectionString};
            if(settings.Keys.Cast<string>().Any(key=>key.Equals("Password",StringComparison.OrdinalIgnoreCase)||key.Equals("Pwd",StringComparison.OrdinalIgnoreCase)||key.Equals("User ID",StringComparison.OrdinalIgnoreCase)||key.Equals("Username",StringComparison.OrdinalIgnoreCase)||key.Equals("UserId",StringComparison.OrdinalIgnoreCase)))throw access.Reject("postgres-application",connectionString,"Connect","ACCESS.POSTGRES.INLINE_CREDENTIALS");
            host=settings.TryGetValue("Host",out var h)?Convert.ToString(h,CultureInfo.InvariantCulture)!:"";database=settings.TryGetValue("Database",out var d)?Convert.ToString(d,CultureInfo.InvariantCulture)!:"";port=settings.TryGetValue("Port",out var p)?Convert.ToInt32(p,CultureInfo.InvariantCulture):5432;
        }
        catch(CaseAccessException){throw;}catch{throw access.Reject("postgres-application",connectionString,"Connect","ACCESS.POSTGRES.SETTINGS_INVALID");}
        if(host!="127.0.0.1"||port!=15432||database!=expectedDatabase)throw access.Reject("postgres-application",connectionString,"Connect","ACCESS.POSTGRES.DESTINATION");
        access.Require("postgres-application",$"postgres://{host}:{port}/{database}/{expectedPrincipal}","Connect");
    }
}
