public static class AuditProbeReservation
{
 public static void RequireSingleFactCapacity(int declaredSnapshotBytes,long totalBytes)
 {if(declaredSnapshotBytes<1||17L*declaredSnapshotBytes+4608>totalBytes)throw new InvalidDataException("AUDIT.PROBE.DECLARED_WORKING_SET_EXCEEDS_BUDGET");}
}
