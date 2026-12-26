using Ifm.FinancialPretradeController;
using TomasAI.IFM.Application.Backtesting.CaseControl;
public sealed class PretradeReceiptTests
{
 static readonly Guid Run=Guid.NewGuid();static ControlAttemptAddress At()=>new(Run,1,new string('a',64),new string('b',64),1);
 static PretradeNoExposure Flat()=>new(1,"FinancialPretradeNoExposure.v1",Run,1,0,0,0,0,0);
 [Fact] public void Exact_flat_observation_is_required()=>FinancialPretradeBoundary.RequireNoExposure(At(),Flat());
 [Theory][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)] public void Every_obligation_type_prevents_retirement(int field){var a=Flat();a=field switch{0=>a with{OrderCount=1},1=>a with{FillCount=1},2=>a with{OpenPositions=1},3=>a with{PendingObligations=1},_=>a with{UnconfirmedBrokerWrites=1}};Assert.Throws<InvalidDataException>(()=>FinancialPretradeBoundary.RequireNoExposure(At(),a));}
 [Fact] public void Foreign_attempt_and_unknown_schema_reject(){Assert.Throws<InvalidDataException>(()=>FinancialPretradeBoundary.RequireNoExposure(At(),Flat() with{RunId=Guid.NewGuid()}));Assert.Throws<InvalidDataException>(()=>FinancialPretradeBoundary.RequireNoExposure(At(),Flat() with{Generation=2}));Assert.Throws<InvalidDataException>(()=>FinancialPretradeBoundary.RequireNoExposure(At(),Flat() with{Version=2}));Assert.Throws<InvalidDataException>(()=>FinancialPretradeBoundary.RequireNoExposure(At(),Flat() with{Contract="Other"}));}
}
