using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

public static class EsDailyQuantityModel
{
    static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
    public static DateTime FlatByUtc(DateOnly date,bool shortened)=>TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(shortened?12:15,45),DateTimeKind.Unspecified),Eastern);
    public static bool ValidGrant(EsDailyExecutionGrant grant) => grant.Envelope.PositionSlots == 1 &&
        (grant.CapitalPolicy is null ? grant.Envelope.GrossContracts == 1 :
            grant.CapitalPolicy.IsQualifiedPaperPolicy && grant.Envelope.GrossContracts is >= 1 and <= 15);
    public static bool ValidQuantity(EsDailyExecutionGrant? grant, int signed) => grant is not null &&
        signed != 0 && Math.Abs((long)signed) <= grant.Envelope.GrossContracts && ValidGrant(grant);
    public static bool Reduces(int position, int delta) => position != 0 && delta != 0 &&
        Math.Sign(position) != Math.Sign(delta) && Math.Abs((long)delta) <= Math.Abs((long)position);
    public static decimal Target(EsDailyCapitalPolicy p) => decimal.Ceiling(p.AllocationPerContract * p.TargetBufferFraction * 100m) / 100m;
    public static decimal Warning(EsDailyCapitalPolicy p) => decimal.Ceiling(p.AllocationPerContract * p.WarningBufferFraction * 100m) / 100m;
    public static int Size(EsDailyCapitalPolicy p, decimal equity, int authorityMaximum) => equity <= 0 ? 0 :
        (int)Math.Min(Math.Min(p.MaximumContracts, authorityMaximum), decimal.Floor(equity /
            (Math.Max(p.AllocationPerContract, p.InitialMarginPerContract) + Target(p) + 2m * (p.CommissionPerSide + p.SlippagePerSide))));
    public static int SizeWithinAuthority(EsDailyExecutionGrant grant,decimal equity,CapacityRequirements unit,decimal lossBudget)
    {
        if(!ValidGrant(grant)||grant.CapitalPolicy is not{} p||unit.GrossContracts!=1||unit.LossCharge<=0)return 0;
        var q=Size(p,equity,grant.Envelope.GrossContracts);
        q=(int)Math.Max(0,Math.Min(q,decimal.Floor(Math.Min(grant.Envelope.LossCharge,lossBudget)/unit.LossCharge)));
        foreach(var exposure in unit.Exposures)
        {
            if(exposure.Measure==CapacityMeasure.PositionSlots||exposure.Amount==0)continue;
            var held=grant.Envelope.Exposures.SingleOrDefault(x=>x.ScopeKind==exposure.ScopeKind&&x.ScopeKey==exposure.ScopeKey&&x.Measure==exposure.Measure&&x.Unit==exposure.Unit);
            if(held is null)return 0;
            q=(int)Math.Min(q,decimal.Floor(Math.Abs(held.Amount)/Math.Abs(exposure.Amount)));
        }
        return q;
    }
    public static bool NeedsReduction(EsDailyCapitalPolicy p, decimal equity, int contracts) => contracts > 0 && equity <
        contracts * (Math.Max(p.AllocationPerContract, p.MaintenancePerContract) + Warning(p) + p.CommissionPerSide + p.SlippagePerSide);
    public static int Retain(EsDailyCapitalPolicy p, decimal equity, int contracts) => contracts <= 0 ? 0 :
        (int)Math.Max(0m, Math.Min(contracts - 1m, decimal.Floor((equity - contracts * (p.CommissionPerSide + p.SlippagePerSide)) /
            (Math.Max(p.AllocationPerContract, p.MaintenancePerContract) + Target(p)))));
}
