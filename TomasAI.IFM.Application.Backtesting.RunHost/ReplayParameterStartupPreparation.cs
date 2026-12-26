using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Supplies authored data after initialization actors are active and before the normal startup generation is applied.</summary>
public sealed class ReplayParameterStartupPreparation(Func<ReplayParameterImportArchive> preparedArchive, HarnessCaseSnapshot snapshot,
    IParameterSetsApi api, ReplayTimeProvider clock, HarnessRunScope owner) : IApplicationStartupPreparation
{
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        var data = snapshot.Read();
        var archive = preparedArchive();
        if (owner.RunId != clock.Identity.RunId || owner.Generation != clock.Identity.Generation
            || clock.GetUtcNow() != data.StartUtc || context.ProcessBootId == Guid.Empty || clock.ReplayFrameId is null)
            throw new InvalidOperationException("HARNESS.PARAMETERS.STARTUP_OWNER_OR_CUT_MISMATCH");
        RequirePinnedPublications(data, archive);
        var receipts = await new ReplayParameterImport(api, clock).ImportAsync(archive, token).ConfigureAwait(false);
        await ReplayWorkerRun.WriteAtomicAsync(owner.ResolveMutableFile("parameter-import-receipts.json"),
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, owner.RunId, owner.Generation,
                StartupRunId = context.ProcessBootId, archive.Sha256, Receipts = receipts }), token).ConfigureAwait(false);
    }

    public static void RequirePinnedPublications(HarnessCase data, ReplayParameterImportArchive archive)
    {
        if (data.Publications.Length == 0) throw new InvalidDataException("HARNESS.PARAMETERS.PUBLICATIONS_REQUIRED");
        var steps = archive.Read().Steps;
        foreach (var expected in data.Publications)
        {
            var assigned = steps.Where(step => step.Operation == ReplayParameterImportOperation.Assign
                && step.Version.Reference.SetId == expected.SetId && step.Version.Reference.Version == expected.Version
                && step.Version.Reference.ComponentCode == expected.Component && step.Version.Reference.PayloadSha256 == expected.PayloadSha256
                && step.Scope?.ScopeSha256 == expected.Scope && step.ExpectedRevision + 1 == expected.AssignmentRevision).ToArray();
            if (assigned.Length != 1 || assigned[0].AvailableAtUtc != expected.AvailableAtUtc || expected.EffectiveFromUtc != data.StartUtc)
                throw new InvalidDataException("HARNESS.PARAMETERS.PINNED_ASSIGNMENT_MISSING:" + expected.Scope);
        }
    }
}
