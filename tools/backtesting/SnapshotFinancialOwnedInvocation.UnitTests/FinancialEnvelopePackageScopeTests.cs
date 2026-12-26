using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FinancialEnvelopePackageScopeTests
{
 static FinancialOwnedInvocationEnvelope Actual(){var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));var p=Path.Combine(root,".artifacts/w04/private/components/f3-financial-pretrade-b61abbc0b72c400398c7337b7fa9f173/runtime/runs/04afb9a0af33247ff5d127012f55922c/financial-inputs/envelope.json");return WorkerV2Files.ReadJson<FinancialOwnedInvocationEnvelope>(p,33554432);}
 [Fact]public void Actual_pretrade_external_sealed_package_and_owned_run_recipes_validate_offline(){var e=Actual();Assert.Equal(e.Worker.Package,e.AdapterPackage);Assert.False(Path.GetFullPath(e.AdapterPackage.Path).StartsWith(Path.GetFullPath(e.Worker.MutableDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));FinancialOwnedEnvelope.Validate(e);}
 [Fact]public void Different_adapter_package_cannot_replace_worker_package(){var e=Actual();Assert.Throws<InvalidDataException>(()=>FinancialOwnedEnvelope.Validate(e with{AdapterPackage=e.Worker.Case}));}
 [Theory][InlineData("Native")][InlineData("Composition")][InlineData("Intent")]public void Run_bound_recipes_remain_owned(string field){var e=Actual();e=field switch{"Native"=>e with{NativeRecipe=e.Worker.Case},"Composition"=>e with{CompositionRecipe=e.Worker.Case},_=>e with{StartupIntent=e.Worker.Case}};Assert.Throws<InvalidDataException>(()=>FinancialOwnedEnvelope.Validate(e));}
}
