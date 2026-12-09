using System.Text;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Protocol-sized summary only; complete facts remain in the owning evidence artifacts.</summary>
public static class ReplayCompletionDetail
{
    public const int MaximumUtf8Bytes = 4096;
    public static string Create(bool reconciled, string[] financial, string[] subscriptions, string[] projections)
    {
        if (reconciled) return "Actual financial, subscription and required projection stores reconcile. Full owning evidence retained.";
        var result = new StringBuilder($"Final checks failed: Financial={financial.Length}; Subscriptions={subscriptions.Length}; RequiredProjections={projections.Length}. Full facts retained in completion-evidence.json and owning original audit artifacts. Examples: ");
        var remaining = MaximumUtf8Bytes - Encoding.UTF8.GetByteCount(result.ToString());
        foreach (var example in financial.Concat(subscriptions).Concat(projections).Distinct(StringComparer.Ordinal).Take(8))
        {
            if (remaining < 8) break;
            var allowed = Math.Min(remaining - 3, 384);
            foreach (var rune in example.EnumerateRunes())
            {
                if (rune.Utf8SequenceLength > allowed) break;
                result.Append(rune.ToString()); allowed -= rune.Utf8SequenceLength; remaining -= rune.Utf8SequenceLength;
            }
            result.Append("; "); remaining -= 2;
        }
        return result.ToString();
    }
}
