using Ifm.SnapshotPreparedHistoryNormalRoot;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
public sealed class ParameterPreparationRouteTests
{
 [Fact]public void Missing_real_preparation_query_actor_is_rejected_before_any_import(){var registry=new PreparedHistoryActorRegistry();var old=registry.ImplementationTypes.Where(t=>t.Name!="ParameterPreparationQueryActor").ToArray();var error=Assert.Throws<InvalidDataException>(()=>PreparedHistoryRequestRoutes.Require(old));Assert.Contains("ParameterPreparation",error.Message);}
 [Fact]public void Both_real_preparation_verbs_resolve_exact_owning_parse_map(){var rows=PreparedHistoryRequestRoutes.Inspect(new());foreach(var name in new[]{nameof(PrepareParameterCommandQuery),nameof(GetParameterCommandEvidenceQuery)})Assert.Single(rows,x=>x.Request.EndsWith("."+name,StringComparison.Ordinal)&&x.Actor=="ParameterPreparationQuery"&&x.ActualOwner.EndsWith(".ParameterPreparationQueryActor",StringComparison.Ordinal));}
}

