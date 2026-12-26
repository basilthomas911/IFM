using TomasAI.IFM.Application.Backtesting.CaseResources;
public class CompressionPolicyTests
{
 [Fact]public void Explicit_gzip_level1_keeps_complete_custom_archive_and_original_ownership_filters(){var actual=CaseDumpCompressionPolicy.Arguments("ifm_w04_admin","actual_run_database");Assert.Equal(new[]{"--format=custom","--compress=gzip:1","--no-owner","--no-privileges","--host=127.0.0.1","--port=15432","--username=ifm_w04_admin","--dbname=actual_run_database"},actual);Assert.DoesNotContain(actual,x=>x.StartsWith("--exclude")||x.StartsWith("--table")||x.StartsWith("--schema")||x=="--no-sync");}
 [Fact]public void Source_principal_and_database_remain_exact_literals_in_separate_arguments(){var actual=CaseDumpCompressionPolicy.Arguments("CaseSensitive_Admin","Bound_Run_Db");Assert.Equal("--username=CaseSensitive_Admin",actual[^2]);Assert.Equal("--dbname=Bound_Run_Db",actual[^1]);Assert.Single(actual,x=>x.StartsWith("--compress="));}
}
