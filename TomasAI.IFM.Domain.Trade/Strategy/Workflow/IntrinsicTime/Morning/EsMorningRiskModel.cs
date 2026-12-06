using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

/// <summary>Immutable inference over an exported sklearn imputer/scaler/logistic pipeline. Never fits a model.</summary>
public sealed class EsMorningRiskModel
{
    static readonly string[] FeatureNames = ["log_duration", "path_efficiency", "pullback_threshold",
        "downside_threshold", "vwap_distance", "vwap_slope_per_minute"];
    readonly double[] medians, means, scales, coefficients;
    readonly double intercept;
    readonly DateOnly forecastStart, forecastEnd;
    public string ModelId { get; }
    public string ContentHash { get; }
    public DateOnly TrainingEnd { get; }
    public double Cutoff { get; }

    EsMorningRiskModel(Artifact value, string hash)
    {
        ModelId = value.ModelId; ContentHash = hash; Cutoff = value.Cutoff; intercept = value.Intercept;
        TrainingEnd = DateOnly.ParseExact(value.TrainEnd, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        forecastStart = DateOnly.ParseExact(value.ForecastMonth + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        forecastEnd = forecastStart.AddMonths(1);
        if (TrainingEnd >= forecastStart || value.TrainCount < 1 || value.TrainIds.Length != value.TrainCount)
            throw new InvalidDataException("MODEL.TRAINING_LEAKAGE_OR_IDENTITY");
        medians = value.Medians; means = value.Means; scales = value.Scales; coefficients = value.Coefficients;
    }

    public static EsMorningRiskModel Read(ReadOnlySpan<byte> bytes, string expectedSha256)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (expectedSha256.Length != 64 || !string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("MODEL.HASH_MISMATCH");
        var value = JsonSerializer.Deserialize<Artifact>(bytes) ?? throw new InvalidDataException("MODEL.MISSING");
        if (value.Schema != "EsMorningRiskModel/v1" || string.IsNullOrWhiteSpace(value.ModelId)
            || value.PositiveClass != "Net<=-0.5*lockedThreshold*50" || value.TrainingRoundTripCost != 27.6m
            || !value.Features.SequenceEqual(FeatureNames) || !double.IsFinite(value.Intercept)
            || !double.IsFinite(value.Cutoff) || value.Cutoff <= 0 || value.Cutoff >= 1)
            throw new InvalidDataException("MODEL.SCHEMA_OR_FEATURES");
        foreach (var vector in new[] { value.Medians, value.Means, value.Scales, value.Coefficients })
            if (vector.Length != FeatureNames.Length || vector.Any(x => !double.IsFinite(x)))
                throw new InvalidDataException("MODEL.INVALID_VECTOR");
        if (value.Scales.Any(x => x <= 0)) throw new InvalidDataException("MODEL.INVALID_SCALE");
        return new(value, hash);
    }

    public EsMorningRiskScore Score(IReadOnlyList<double?> features, DateOnly signalDate)
    {
        ArgumentNullException.ThrowIfNull(features);
        if (signalDate < forecastStart || signalDate >= forecastEnd) throw new InvalidOperationException("MODEL.OUTSIDE_FORWARD_MONTH");
        if (features.Count != FeatureNames.Length) throw new ArgumentException("MODEL.FEATURE_COUNT", nameof(features));
        var z = intercept;
        for (var i = 0; i < features.Count; i++)
        {
            var x = features[i] ?? medians[i];
            if (!double.IsFinite(x)) throw new ArgumentException("MODEL.NONFINITE_FEATURE", nameof(features));
            z += coefficients[i] * ((x - means[i]) / scales[i]);
        }
        if (!double.IsFinite(z)) throw new ArgumentException("MODEL.NONFINITE_LOGIT", nameof(features));
        var probability = z >= 0 ? 1 / (1 + Math.Exp(-z)) : Math.Exp(z) / (1 + Math.Exp(z));
        return new(probability, Cutoff, probability <= Cutoff, ModelId, ContentHash);
    }

    sealed class Artifact
    {
        public string Schema { get; set; } = "";
        public string ModelId { get; set; } = "";
        public string ForecastMonth { get; set; } = "";
        public string TrainEnd { get; set; } = "";
        public int TrainCount { get; set; }
        public string[] TrainIds { get; set; } = [];
        public string[] Features { get; set; } = [];
        public double[] Medians { get; set; } = [];
        public double[] Means { get; set; } = [];
        public double[] Scales { get; set; } = [];
        public double[] Coefficients { get; set; } = [];
        public double Intercept { get; set; }
        public double Cutoff { get; set; }
        public string PositiveClass { get; set; } = "";
        public decimal TrainingRoundTripCost { get; set; }
    }
}

public sealed record EsMorningRiskScore(double RiskScore, double Cutoff, bool Accepted, string ModelId, string ModelHash);
