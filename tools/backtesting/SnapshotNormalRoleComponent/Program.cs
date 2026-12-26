using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

if (args.Length != 1 || File.Exists(args[0])) throw new ArgumentException("A new component receipt path is required.");
var passed = new List<string>();
void Check(bool value, string name) { if (!value) throw new InvalidDataException(name); passed.Add(name); }
void Reject<T>(Action action, string name) where T : Exception
{ try { action(); } catch (T) { passed.Add(name); return; } throw new InvalidDataException("Did not reject: " + name); }
var clock = new ControlledPhysicalClock();
var limits = new EsDailyCanonicalLimits(128, 1048576, 100000);
var opts = new EsDailySnapshotNonfinancialRoleOptions("Normal.Nonfinancial.v1", "IFM.Controlled", "Scope.1", "ES20270319",
    new DateOnly(2026, 12, 21), "UTC.Physical.Controlled", clock.GetUtcNow().AddHours(1),
    TimeSpan.FromHours(1), TimeSpan.FromSeconds(1), 2, 2, 1, 1048576);
EsDailyStrategySnapshot Input(string group = "group1") => new()
{
    Identity = new(new("StrategySnapshot"), opts.Namespace, opts.EvaluationScopeId, Guid.NewGuid(),
        "evaluation", "snapshot", group, EsDailyStrategyCode.MorningBull, "Daily", "Component.v1")
};
using var owner = new EsDailySnapshotNonfinancialRole(opts, clock, limits, _ => throw new InvalidOperationException("No business invocation permitted"));
Check(owner.Capability is { AllowFinancialCommit: false, AllowStrategyAudit: true }, "explicit_nonfinancial_capability");
Check(owner.Collected.IsEmpty, "empty_collector_no_business_invoked");
Check(owner.Preparation is EsDailySnapshotOpeningPreparation, "actual_pure_preparation");
var mapping = new SnapshotScenarioClock(owner.Mapping);
Check(mapping.IsIdentityMapping && owner.Mapping.PhysicalDomain != owner.Mapping.SourceDomain, "truthful_identity_clock_runtime_compatible");
var original = owner.Deadline(Input());
clock.Advance(TimeSpan.FromMilliseconds(200));
Check(owner.Deadline(Input()) == original, "same_group_deadline_never_rearmed");
Check(owner.Deadline(Input("group2")) > original, "distinct_group_own_physical_deadline");
Reject<InvalidOperationException>(() => owner.Deadline(Input("group3")), "finite_deadline_capacity_no_eviction");
var missing = Input();
Check(owner.Deadline(missing) == original, "missing_business_facts_do_not_gate_technical_ownership");
Reject<InvalidDataException>(() => owner.Deadline(missing with { Identity = missing.Identity with { Namespace = "foreign" } }), "foreign_namespace_rejected");
Reject<InvalidDataException>(() => owner.Deadline(missing with { InstrumentSession = EsDailyField<EsDailyInstrumentSession>.Present(new() { Contract = EsDailyField<string>.Present("ES20261218") }) }), "contradictory_contract_rejected");
Reject<InvalidDataException>(() => owner.Deadline(missing with { InstrumentSession = EsDailyField<EsDailyInstrumentSession>.Present(new() { ValueDate = EsDailyField<string>.Present("2026-12-22") }) }), "contradictory_session_rejected");
Reject<OperationCanceledException>(() => owner.ResolveAsync(missing, null, [], new CancellationToken(true)).GetAwaiter().GetResult(), "cancellation_before_strategy");
Reject<ArgumentException>(() => new EsDailySnapshotNonfinancialRole(opts with { MaximumClaims = 0 }, clock, limits, _ => { }), "zero_claim_bound_rejected");
Reject<ArgumentException>(() => EsDailySnapshotPhysicalClock.IdentityMapping("UTC"), "physical_source_domain_alias_rejected");
using (var expiring = new EsDailySnapshotNonfinancialRole(opts with { AdmissionExpiresUtc = clock.GetUtcNow().AddMilliseconds(100) }, clock, limits, _ => { }))
{
    Check(expiring.Deadline(Input()) == expiring.Options.AdmissionExpiresUtc, "deadline_capped_by_immutable_admission");
    clock.Advance(TimeSpan.FromMilliseconds(101));
    Reject<InvalidOperationException>(() => expiring.Deadline(Input()), "expired_admission_cannot_resume");
    clock.RollbackWall(TimeSpan.FromSeconds(1));
    Reject<InvalidOperationException>(() => expiring.Deadline(Input()), "observed_expiry_latched_across_wall_rollback");
}
var monotonic = new ControlledPhysicalClock();
using (var expiring = new EsDailySnapshotNonfinancialRole(opts with { MaximumLifetime = TimeSpan.FromSeconds(1) }, monotonic, limits, _ => { }))
{
    monotonic.Advance(TimeSpan.FromSeconds(2)); monotonic.RollbackWall(TimeSpan.FromMinutes(1));
    Reject<InvalidOperationException>(() => expiring.Deadline(Input()), "wall_clock_rollback_cannot_extend_monotonic_lifetime");
}
owner.Dispose();
Reject<ObjectDisposedException>(() => owner.Deadline(Input()), "retired_owner_cannot_reopen");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
File.WriteAllText(args[0], JsonSerializer.Serialize(new { schema = "IFM.SP11b.NormalRoleComponent.v1", passed, count = passed.Count,
    scope = "Frozen v9 Domain/Core dependencies plus linked new owner/clock source; no evaluator, strategy, host, DB or lifecycle invocation. Actual public-root integration and claims behavior remain separately unqualified." }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"PASS {passed.Count}");

sealed class ControlledPhysicalClock : TimeProvider
{
    DateTimeOffset wall = new(2026, 12, 21, 14, 0, 0, TimeSpan.Zero); long ticks;
    public override DateTimeOffset GetUtcNow() => wall;
    public override long GetTimestamp() => ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public void Advance(TimeSpan span) { wall += span; ticks += span.Ticks; }
    public void RollbackWall(TimeSpan span) => wall -= span;
}
