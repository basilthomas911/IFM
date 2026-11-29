using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed record EmulatorRecoveredOpeningLeg(string ContractId, string ExternalExecutionId, int SignedQuantity,
    decimal Price, decimal Commission, decimal OriginalMultiplier, decimal VerifiedMultiplier);
public sealed record EmulatorRecoveredOpening(string TradeIdentity, string BrokerOrderPrefix, EmulatorRecoveredOpeningLeg[] Legs);
public sealed record EmulatorPositionRecoveryReceipt(Guid OperationId, string InputHash, string OriginalLedgerHash,
    string FinancialEvidenceHash, EmulatorRecoveredOpening[] Openings, decimal CashAdjustment, DateTime RecoveredAtUtc);

public sealed partial class EmulatorLedger
{
    readonly Dictionary<Guid,EmulatorPositionRecoveryReceipt> _positionRecoveries=[];
    static EmulatorPositionRecoveryReceipt CopyPositionRecovery(EmulatorPositionRecoveryReceipt value) => value with {
        Openings=value.Openings.Select(x=>x with {Legs=[..x.Legs]}).ToArray() };

    /// <summary>Restores absent historical exposure from cash-carried executions, without publishing another fill.</summary>
    public EmulatorPositionRecoveryReceipt RecoverHistoricalOpeningPositions(Guid operationId,string originalLedgerHash,
        string financialEvidenceHash,IReadOnlyList<EmulatorRecoveredOpening> openings)
    {
        ArgumentNullException.ThrowIfNull(openings);
        lock(_sync) return Transact(()=>
        {
            var items=openings.OrderBy(x=>x.TradeIdentity,StringComparer.Ordinal).Select(x=>x with {
                Legs=x.Legs.OrderBy(l=>l.ExternalExecutionId,StringComparer.Ordinal).ToArray() }).ToArray();
            static bool Hash(string value)=>value is {Length:64} && value.All(Uri.IsHexDigit);
            if(operationId==Guid.Empty || !Hash(originalLedgerHash) || !Hash(financialEvidenceHash) || items.Length is <1 or >10 ||
                items.Select(x=>x.TradeIdentity).Distinct(StringComparer.Ordinal).Count()!=items.Length ||
                items.SelectMany(x=>x.Legs).Select(x=>x.ExternalExecutionId).Distinct(StringComparer.Ordinal).Count()!=items.Sum(x=>x.Legs.Length))
                throw new ArgumentException("Unique historical openings and identified ledger/financial evidence required.");
            var input=Fingerprint(new{originalLedgerHash,financialEvidenceHash,Openings=items});
            if(_positionRecoveries.TryGetValue(operationId,out var prior))return prior.InputHash==input ? CopyPositionRecovery(prior)
                : throw new InvalidDataException("Position recovery identity conflicts.");
            if(LedgerHash!=originalLedgerHash || _positionRecoveries.Values.Any(r=>r.Openings.Any(o=>items.Any(x=>
                x.TradeIdentity==o.TradeIdentity || x.BrokerOrderPrefix==o.BrokerOrderPrefix))))
                throw new InvalidDataException("Opening positions were recovered already or checkpoint changed.");
            decimal delta=0;
            foreach(var opening in items)
            {
                if(string.IsNullOrWhiteSpace(opening.TradeIdentity) || string.IsNullOrWhiteSpace(opening.BrokerOrderPrefix) ||
                    opening.Legs.Length!=4 || opening.Legs.Select(l=>l.ContractId).Distinct(StringComparer.Ordinal).Count()!=4 ||
                    _orders.Keys.Any(id=>id==opening.BrokerOrderPrefix || id.StartsWith(opening.BrokerOrderPrefix+".",StringComparison.Ordinal)))
                    throw new InvalidDataException("Recovery requires a complete absent four-leg historical opening.");
                var carried=_historicalCash.Values.SelectMany(r=>r.Evidence).Where(x=>x.Reason==EmulatorHistoricalCashReason.OpeningCarryForward &&
                    x.BrokerOrderId==opening.BrokerOrderPrefix).ToArray();
                if(carried.Length!=8)throw new InvalidDataException("Complete prior opening cash carry-forward required; cash cannot be imported twice.");
                foreach(var leg in opening.Legs)
                {
                    if(string.IsNullOrWhiteSpace(leg.ContractId) || string.IsNullOrWhiteSpace(leg.ExternalExecutionId) || leg.SignedQuantity==0 ||
                        leg.Price<=0 || leg.Commission<0 || leg.OriginalMultiplier<=0 || leg.VerifiedMultiplier<=0 ||
                        carried.Count(x=>x.SourceReference==leg.ExternalExecutionId && x.CashMovement==-leg.SignedQuantity*leg.Price*leg.OriginalMultiplier)!=1 ||
                        carried.Count(x=>x.SourceReference==leg.ExternalExecutionId+":commission" && x.CashMovement==-leg.Commission)!=1)
                        throw new InvalidDataException("Imported exposure must match each original cash-carried execution and commission exactly.");
                    delta-=leg.SignedQuantity*leg.Price*(leg.VerifiedMultiplier-leg.OriginalMultiplier);
                    _positions.TryGetValue(leg.ContractId,out var existing);
                    var old=existing?.SignedQuantity??0;var quantity=checked(old+leg.SignedQuantity);
                    if(quantity==0)_positions.Remove(leg.ContractId);
                    else {
                        var price=old==0 || Math.Sign(old)!=Math.Sign(quantity) ? leg.Price
                            : Math.Sign(old)==Math.Sign(leg.SignedQuantity) ? (Math.Abs(old)*existing!.AveragePrice+Math.Abs(leg.SignedQuantity)*leg.Price)/Math.Abs(quantity)
                            : existing!.AveragePrice;
                        _positions[leg.ContractId]=new(leg.ContractId,quantity,price);
                    }
                }
            }
            if(decimal.Round(delta,2)!=delta)throw new InvalidDataException("Recovery must resolve to currency cents.");
            _cash+=delta;
            var receipt=new EmulatorPositionRecoveryReceipt(operationId,input,originalLedgerHash,financialEvidenceHash,items,delta,_clock.UtcNow);
            _positionRecoveries.Add(operationId,receipt);
            Append("HistoricalOpeningPositionRecovery",string.Join(',',items.Select(x=>x.TradeIdentity)),operationId);Persist();
            return CopyPositionRecovery(receipt);
        });
    }
}
