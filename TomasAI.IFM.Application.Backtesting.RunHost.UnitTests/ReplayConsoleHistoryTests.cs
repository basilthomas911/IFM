using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.StatusConsole;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayConsoleHistoryTests
{
    [Theory]
    [InlineData("-1")][InlineData("1.1")][InlineData("1&consoleAfter=2")][InlineData("")]
    public void Console_cursor_rejects_invalid_or_ambiguous_values(string value)
    {
        var context=new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.QueryString=new("?consoleAfter="+value);
        Assert.Throws<ArgumentException>(()=>BacktestingReadonlyPublications.ReadConsoleCursor(context.Request.Query));
    }
    [Fact]
    public void Console_follow_uses_its_own_cursor_without_changing_strategy_pagination()
    {
        var context=new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.QueryString=new("?consoleAfter=19&beforeAt=2026-11-04T14%3A30%3A00Z&beforeSequence=8&beforeWorkflowId=bba2fd2d-b326-4fa3-a070-37f343b1a54c");
        Assert.Equal(19,BacktestingReadonlyPublications.ReadConsoleCursor(context.Request.Query));
        Assert.Equal(8,BacktestingReadonlyPublications.ReadCursor(context)!.BeforeSequence);
    }
    [Fact]
    public void Original_status_event_identity_time_and_message_survive_snapshot_and_follow()
    {
        var owner = new HarnessRunScope(Guid.NewGuid(), 1, Path.GetTempPath());
        var history = new HarnessPublicationHistory<StatusConsoleLoggedEvent>(owner, 8192);
        var at = new DateTime(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
        var first = new StatusConsoleLoggedEvent { Id = Guid.NewGuid(),
            Subject = new ActorSubject(ActorType.Notify, StatusConsoleLoggedEvent.Actor, StatusConsoleLoggedEvent.Verb, "System"),
            StatusConsoleLog = new(at, 0, LogSourceType.System, "Preparing first five-minute indicators") };
        history.Append(owner, first.Id, first);
        var snapshot = history.Read(owner, 0, 128);
        Assert.Equal(first.Id, snapshot.Items[0].Value.Id);
        Assert.Equal(at, snapshot.Items[0].Value.StatusConsoleLog.StatusDate);
        Assert.Equal(first.StatusConsoleLog.Message, snapshot.Items[0].Value.StatusConsoleLog.Message);
        var second = first with { Id = Guid.NewGuid(), StatusConsoleLog = first.StatusConsoleLog with { Message = "Indicators ready" } };
        history.Append(owner, second.Id, second);
        Assert.Equal("Indicators ready", Assert.Single(history.Read(owner, snapshot.ThroughSequence, 128).Items).Value.StatusConsoleLog.Message);
        Assert.Equal(first.StatusConsoleLog.Message, snapshot.Items[0].Value.StatusConsoleLog.Message);
    }
}
