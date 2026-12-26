using System.Security.Cryptography;
using System.Text.Json;
public sealed class AdmissionTests
{
 static readonly string Root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.artifacts/sp16/native-journal-guard-inputs"));
 static (NativeJournalProbeAdmission Admission,string File) Fixture()
 {
  var directory=Path.Combine(Root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);var path=Path.Combine(directory,"pin.bin");File.WriteAllBytes(path,[1,2,3]);var pin=new NativeJournalProbeFile(path,3,Convert.ToHexStringLower(SHA256.HashData([1,2,3])));return(new("IFM.SP16.NativeJournalRootAdmission.v1",false,pin,pin,[pin],4294967296,240000,300000,pin,pin,pin,pin,pin,[pin]),path);
 }
 [Fact]public void Explicit_false_admission_can_be_reviewed_without_authorizing_any_effect(){var f=Fixture();f.Admission.Validate();Assert.False(f.Admission.Admitted);}
 [Theory][InlineData(0)][InlineData(240001)]public void Probe_budget_outside_finite_recipe_is_rejected(int value){var f=Fixture();Assert.Throws<InvalidDataException>(()=>(f.Admission with{MaximumProbeMilliseconds=value}).Validate());}
 [Fact]public void Contradictory_alias_pin_is_rejected_before_any_file_open(){var f=Fixture();Assert.Throws<InvalidDataException>(()=>(f.Admission with{ProbeAssembly=f.Admission.ProbeAssembly with{Sha256=new('a',64)}}).Validate());}
 [Fact]public void Duplicate_roster_is_rejected(){var f=Fixture();Assert.Throws<InvalidDataException>(()=>(f.Admission with{Pins=[f.Admission.Pins[0],f.Admission.Pins[0]]}).Validate());}
 [Fact]public void Held_original_pin_blocks_mutation_and_later_tampering_is_detected()
 {
  var f=Fixture();using(f.Admission.HoldPins())Assert.Throws<IOException>(()=>File.WriteAllBytes(f.File,[9,9,9]));File.WriteAllBytes(f.File,[9,9,9]);Assert.Throws<InvalidDataException>(()=>f.Admission.HoldPins());
 }
 [Fact]public void Exact_admission_bytes_are_required()
 {
  var f=Fixture();var path=Path.Combine(Path.GetDirectoryName(f.File)!,"admission.json");var bytes=JsonSerializer.SerializeToUtf8Bytes(f.Admission);File.WriteAllBytes(path,bytes);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));Assert.False(NativeJournalProbeAdmission.Read(path,hash).Admitted);Assert.Throws<InvalidDataException>(()=>NativeJournalProbeAdmission.Read(path,new('b',64)));
 }
}
