using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using Xunit;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyCapacityHashCompatibilityTests
{
    [Fact]
    public void IndexedLimitsPreserveDuplicateScopeAndCommittedCapacityChecks()
    {
        var fixture = new EsDailyExecutionStateTests.Fixture();
        var limits = fixture.Grant.Limits;
        var vector = fixture.Requirements;
        var item = limits[0];
        var used = new CapacityUsed(item.ScopeKind, item.ScopeKey, item.Measure, item.Unit, 1, -2, 3);
        void Validate(CapacityLimit[] available, params CapacityUsed[] usage)
            => CapacityAdmissionModel.ValidateEnvelope(vector, vector, 10000m, 0, 0, available, usage);

        Validate(limits);
        Validate([item with { Maximum = item.Maximum + 6 }, .. limits[1..]], used);
        Assert.Equal(FinancialReasons.InsufficientCapacity,
            Assert.Throws<FinancialOperationException>(() => Validate(limits, used)).Code);
        Assert.Equal(FinancialReasons.InvalidContract,
            Assert.Throws<FinancialOperationException>(() => Validate(limits, used, used)).Code);
        Assert.Equal(FinancialReasons.InvalidContract,
            Assert.Throws<FinancialOperationException>(() => Validate([.. limits, item])).Code);
        Assert.Equal(FinancialReasons.AuthorityDenied,
            Assert.Throws<FinancialOperationException>(() => Validate(limits[1..])).Code);
        var duplicate = vector with { Exposures = [.. vector.Exposures, vector.Exposures[0]] };
        Assert.Throws<FinancialOperationException>(() =>
            CapacityAdmissionModel.ValidateScopeVector(duplicate, vector.Exposures[0].ScopeKind, vector.Exposures[0].ScopeKey, true));
    }

    [Fact]
    public void DirectUtf8HashMatchesHistoricalCanonicalIdentityAcrossAllSupportedVectorLengths()
    {
        string[] keys = ["ES", "a", "A", "α/\\USD", "quote\"\n\t", "<&>+", "ß", "😀", ""];
        decimal[] amounts = [0m, -0.00m, 0.0000000000000000000000000001m, -1.000m, 1.2300m,
            1.0000000000000000000000000001m, decimal.MinValue, decimal.MaxValue, 100000m];
        var random = new Random(1301);
        for (var length = 0; length <= 256; length++)
        {
            var vector = new CapacityRequirements
            {
                ContentHash = "excluded", Currency = "USD", SettlementCash = amounts[length % amounts.Length],
                GrossContracts = length, FeeReserve = 1.300m, MarginRequirement = 25000m, AccountingMethodVersion = 1,
                GrossNotional = 301250.000m, LossCharge = .000001m, PositionSlots = 1,
                Exposures = Enumerable.Range(0, length).Select(i => new CapacityExposure
                {
                    ScopeKind = (CapacityScopeKind)random.Next(1, 5), ScopeKey = keys[random.Next(keys.Length)],
                    Measure = (CapacityMeasure)random.Next(1, 7), Unit = (CapacityUnit)random.Next(1, 4),
                    Amount = i % 2 == 0 ? amounts[i % amounts.Length] : new decimal(random.Next(), random.Next(),
                        random.Next(), i % 3 == 0, (byte)random.Next(29)), MethodVersion = 1
                }).ToArray()
            };
            var historical = FinancialCanonicalHash.Compute(vector with
            {
                ContentHash = string.Empty,
                Exposures = vector.Exposures.OrderBy(x => x.ScopeKind).ThenBy(x => x.ScopeKey, StringComparer.Ordinal)
                    .ThenBy(x => x.Measure).ThenBy(x => x.Unit).ToArray()
            });
            Assert.Equal(historical, FinancialCanonicalHash.Requirements(vector));
        }
    }
}
