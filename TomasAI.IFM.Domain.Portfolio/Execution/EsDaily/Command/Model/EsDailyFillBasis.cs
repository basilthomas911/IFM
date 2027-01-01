namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>Replay of actual matched fills only; a reduction retains the untouched opening basis.</summary>
public sealed class EsDailyFillBasis
{
    readonly Dictionary<int, (int Quantity, decimal Notional)> positions = [];
    public void Open(int tradeId, int signedQuantity, decimal price)
    {
        if (tradeId <= 0 || signedQuantity == 0 || Math.Abs((long)signedQuantity) > 15 || price <= 0 || positions.ContainsKey(tradeId))
            throw new InvalidOperationException("Invalid or duplicate ES opening basis.");
        positions.Add(tradeId, (signedQuantity, price * signedQuantity * 50m));
    }
    public decimal Close(int tradeId, int signedQuantity)
    {
        if (!positions.TryGetValue(tradeId, out var prior) || !EsDailyQuantityModel.Reduces(prior.Quantity, signedQuantity))
            throw new InvalidOperationException("Missing, reversed or excessive matching ES opening basis.");
        // Preserve exact legacy decimal representation when the close is complete.
        var matched = Math.Abs((long)signedQuantity) == Math.Abs((long)prior.Quantity) ? prior.Notional :
            prior.Notional * Math.Abs((decimal)signedQuantity) / Math.Abs((decimal)prior.Quantity);
        var remaining = checked(prior.Quantity + signedQuantity);
        if (remaining == 0) positions.Remove(tradeId);
        else positions[tradeId] = (remaining, prior.Notional - matched);
        return matched;
    }
    public (int Quantity, decimal Notional)? Remaining(int tradeId) => positions.TryGetValue(tradeId, out var p) ? p : null;
}
