public sealed class BacktestingResidentFinancialResourcesTests
{
 const string Principal="ifm_ram_5fce6c677d89485483b22fc8bfe68713";
 static readonly string Password=new('a',64);
 const string Original="host: 127.0.0.1\nport: 14223\naccounts {\n old_account {\n jetstream: enabled\n users: [ { user: \"old_user\", password: \"preserved-private-value\" } ]\n }\n}\n";
 [Fact]
 public void Appending_preserves_all_original_account_bytes_and_uses_newline_stanza()
 {
  var candidate=BacktestingResidentFinancialResources.AppendNatsAccount(Original,Principal,Password);
  var insertion=Original.LastIndexOf('}');
  Assert.StartsWith(Original[..insertion],candidate);Assert.EndsWith(Original[insertion..],candidate);
  Assert.Contains("old_account",candidate);Assert.Contains("preserved-private-value",candidate);
  var added=candidate.Substring(insertion,candidate.Length-Original.Length);
  Assert.Contains($"user: \"{Principal}\", password: \"{Password}\"",added);Assert.DoesNotContain(";",added);
 }
 [Fact]
 public void Duplicate_or_nonrun_account_and_invalid_password_are_rejected_before_install()
 {
  var candidate=BacktestingResidentFinancialResources.AppendNatsAccount(Original,Principal,Password);
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentFinancialResources.AppendNatsAccount(candidate,Principal,Password));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentFinancialResources.AppendNatsAccount(Original,"Development",Password));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentFinancialResources.AppendNatsAccount(Original,Principal,"unsafe\npassword"));
 }
}
