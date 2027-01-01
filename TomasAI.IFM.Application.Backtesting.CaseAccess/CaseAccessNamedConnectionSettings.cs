using TomasAI.IFM.Shared.Storage;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;
/// <summary>Consumed normal named-setting boundary; no raw CQL/provider or undeclared connection can be resolved through it.</summary>
public sealed class CaseAccessNamedConnectionSettings:IDbConnectionSettings
{
    readonly IDbConnectionSettings inner;readonly CaseAccessPostgresSettings guard;readonly Func<string> actualPrincipal;readonly HashSet<string> names;readonly CaseAccessSession access;readonly string databaseIdentity,principalIdentity;
    public CaseAccessNamedConnectionSettings(IDbConnectionSettings inner,CaseAccessSession access,string database,string principal,Func<string> actualPrincipal,IEnumerable<string> declaredNames)
    {this.inner=inner;this.access=access;guard=new(access,database,principal);databaseIdentity=database;principalIdentity=principal;this.actualPrincipal=actualPrincipal;names=new(declaredNames,StringComparer.Ordinal);if(names.Count is <1 or >128)throw new CaseAccessException("ACCESS.POSTGRES.NAMED_ROSTER_REQUIRED");}
    public IDbConnectionSetting this[string name]
    {
        get
        {
            if(!names.Contains(name))throw access.Reject("postgres-application",name,"Connect","ACCESS.POSTGRES.UNDECLARED_NAME");
            var value=inner[name]??throw access.Reject("postgres-application",name,"Connect","ACCESS.POSTGRES.MISSING_SETTING");
            // Snapshot mutable underlying setting values; never return an unguarded mutable provider object.
            var result=new Setting(value.Name,value.ConnectionString,value.ProviderName,guard,actualPrincipal);result.Require();return result;
        }
    }
    public int Count=>inner.Count;
    public IDbConnectionSettings Add(string name,string connectionString,string providerName)
    {
        if(!names.Contains(name))throw access.Reject("postgres-application",name,"Connect","ACCESS.POSTGRES.UNDECLARED_NAME");guard.Require(providerName,connectionString,actualPrincipal());
        return new CaseAccessNamedConnectionSettings(inner.Add(name,connectionString,providerName),access,databaseIdentity,principalIdentity,actualPrincipal,names);
    }
    public static CaseAccessNamedConnectionSettings Create(IDbConnectionSettings inner,CaseAccessSession access,string database,string principal,Func<string> actualPrincipal,IEnumerable<string> declaredNames)
        =>new(inner,access,database,principal,actualPrincipal,declaredNames);
    sealed class Setting(string name,string connection,string provider,CaseAccessPostgresSettings guard,Func<string> actualPrincipal):IDbConnectionSetting
    {
        public void Require()=>guard.Require(provider,connection,actualPrincipal());
        public string Name=>name;public string ConnectionString{get{Require();return connection;}}public string ProviderName{get{Require();return provider;}}
    }
}
