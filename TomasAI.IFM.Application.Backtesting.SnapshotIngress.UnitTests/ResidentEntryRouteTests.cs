using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
public sealed class ResidentEntryRouteTests
{
    [Fact]
    public async Task ResidentPublicationCannotStartAnotherFinancialWorkflow()
    {
        // No broker, preparation, actor service or funding binding is constructed.
        // An incomplete resident publication must not become an alternate executable route.
        await new EsDailyOpeningDispatch().DispatchAsync(new EsDailySessionStateSnapshottedEvent(), null!);
    }
}
