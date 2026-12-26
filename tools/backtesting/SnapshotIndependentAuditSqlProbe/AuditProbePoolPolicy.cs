using Npgsql;
public static class AuditProbePoolPolicy
{
 public static void Normalize(NpgsqlConnectionStringBuilder connection)
 {connection.CommandTimeout=DatabaseProbeProfile.Create().IoSeconds;connection.MaxAutoPrepare=16;connection.AutoPrepareMinUsages=2;}
}
