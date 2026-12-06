using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyArchiveImportTests
{
    static (ImportEsDailyArchiveSessionCommand Command, EsDailyArchiveImportResult Result) Fixture()
    {
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 6, 1), "ES20260618", "RawWithInitialBarCalibration.v1");
        var command = new ImportEsDailyArchiveSessionCommand { CommandId = Guid.NewGuid(), EntityId = id,
            ManifestSha256 = new('a', 64), EntryKey = "2026-06-01", Subject = new(ActorType.Command,
                ActivateEsDailySessionCommand.Actor, ImportEsDailyArchiveSessionCommand.Verb, id.Format()) };
        var result = new EsDailyArchiveImportResult(new() { Date = id.Date, Contract = id.Contract, SourceLineage = id.SourceLineage,
            SourceResolution = "RawTrades.v1", Eligible = true, EligibilityReason = "UnitFixture", SourceOrdinal = 100,
            CompletedThroughNs = 1780343700000000000 }, new(command.ManifestSha256, command.EntryKey, new('b',64), new('c',64),100,200,
                "ES.Daily.LocalArchiveCapture.v1",true), new(2026,6,1,13,30,0,DateTimeKind.Utc), new(2026,6,1,19,55,0,DateTimeKind.Utc));
        return (command,result);
    }

    [Fact]
    public void Import_commits_completed_capture_only_state_and_cannot_open_a_trade()
    {
        var (command, result) = Fixture(); var state = new EsDailySessionCommandState();
        Assert.True(EsDailySessionCommands.ImportArchive(command,state,result).Success);
        Assert.True(state.Definition!.Completed); Assert.True(state.Definition.Activation.CaptureOnly);
        Assert.Empty(state.Definition.Decisions); Assert.Null(state.Definition.CapacityDecisionId);
        Assert.Equal(result.Provenance,state.Definition.ArchiveImport);
        Assert.Equal(1,state.Definition.Revision);
        var restored = MessagePackSerializer.Deserialize<EsDailySessionDefinition>(MessagePackSerializer.Serialize(state.Definition));
        Assert.Equal(result.Provenance,restored.ArchiveImport);
    }

    [Fact]
    public void Identical_retry_is_idempotent_and_conflicting_manifest_is_rejected()
    {
        var (command,result)=Fixture();var state=new EsDailySessionCommandState();
        EsDailySessionCommands.ImportArchive(command,state,result);
        Assert.True(EsDailySessionCommands.ImportedDuplicate(command,state));
        Assert.True(EsDailySessionCommands.ImportArchive(command,state,result).Success);
        Assert.Equal(1,state.Definition!.Revision);
        Assert.Throws<InvalidOperationException>(()=>EsDailySessionCommands.ImportedDuplicate(command with { ManifestSha256=new('d',64) },state));
    }

    [Theory]
    [InlineData("rows")]
    [InlineData("scope")]
    [InlineData("warmup")]
    [InlineData("manifest")]
    public void Forged_or_incomplete_import_result_cannot_be_committed(string change)
    {
        var (command,result)=Fixture();result=change switch
        {
            "rows"=>result with { Provenance=result.Provenance with { OriginalRows=99 } },
            "scope"=>result with { Summary=result.Summary with { Contract="NQ20260618" } },
            "warmup"=>result with { Provenance=result.Provenance with { WarmupBars=199 } },
            _=>result with { Provenance=result.Provenance with { ManifestSha256=new('d',64) } }
        };
        var state=new EsDailySessionCommandState();
        Assert.Throws<InvalidOperationException>(()=>EsDailySessionCommands.ImportArchive(command,state,result));
        Assert.Null(state.Definition);
    }
}
