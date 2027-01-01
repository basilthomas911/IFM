using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class NatsRetirementOwnershipTests
{
 const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";const string Instance="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 static string Exe=>Path.GetFullPath("controlled-nats.exe");
 static CaseResourceProcessPin[] Files()=>new[]{new CaseResourceProcessPin(Path.GetFullPath("nats.conf"),12,H),new CaseResourceProcessPin(Path.GetFullPath("system.secret"),64,H),new CaseResourceProcessPin(Path.GetFullPath("account.active.json"),100,H)};
 static NatsInfrastructureOwnership Good()=>new(1,Instance,3,new(123,456,Exe,H,"SERVER_CONTROLLED",Path.GetFullPath("nats.conf"),H),Files());
 static void Verify(NatsInfrastructureOwnership value,long epoch=4,CaseResourceProcessPin[]? actual=null)=>CaseOwnedResourceBackend.ValidateOwnershipSnapshot(value,Instance,epoch,Exe,H,actual??Files());
 [Fact]public void New_epoch_accepts_exact_durable_owner_process_and_entire_roster()=>Verify(Good());
 [Theory][InlineData(2)][InlineData(3)]public void Same_or_older_epoch_cannot_adopt(long epoch)=>Assert.Throws<InvalidDataException>(()=>Verify(Good(),epoch));
 [Theory][InlineData("version")][InlineData("instance")][InlineData("epoch")][InlineData("pid")][InlineData("start")][InlineData("server")][InlineData("executable")][InlineData("image")][InlineData("config")]
 public void Owner_identity_changes_rejected(string field){var s=Good();s=field switch{"version"=>s with{Version=2},"instance"=>s with{InfrastructureInstance=new string('b',32)},"epoch"=>s with{WriterEpoch=0},"pid"=>s with{Process=s.Process with{ProcessId=0}},"start"=>s with{Process=s.Process with{StartedUtcTicks=0}},"server"=>s with{Process=s.Process with{ServerId=""}},"executable"=>s with{Process=s.Process with{ExecutablePath=Path.GetFullPath("foreign.exe")}},"image"=>s with{Process=s.Process with{ExecutableSha256=new string('b',64)}},_=>s with{Process=s.Process with{ConfigSha256=new string('b',64)}}};Assert.Throws<InvalidDataException>(()=>Verify(s));}
 [Fact]public void Config_account_or_secret_bytes_changed_rejected(){foreach(var i in Enumerable.Range(0,3)){var files=Files();files[i]=files[i] with{Sha256=new string('b',64)};Assert.Throws<InvalidDataException>(()=>Verify(Good(),actual:files));}}
 [Fact]public void Missing_roster_entry_rejected()=>Assert.Throws<InvalidDataException>(()=>Verify(Good(),actual:Files()[..2]));
 [Fact]public void Extra_account_rejected()=>Assert.Throws<InvalidDataException>(()=>Verify(Good(),actual:[..Files(),new(Path.GetFullPath("foreign.active.json"),100,H)]));
 [Fact]public void Reordered_roster_not_reinterpreted()=>Assert.Throws<InvalidDataException>(()=>Verify(Good(),actual:Files().Reverse().ToArray()));
 [Fact]public void Duplicate_roster_rejected(){var f=Files();f[2]=f[1];Assert.Throws<InvalidDataException>(()=>Verify(Good() with{Files=f},actual:f));}
 [Fact]public void Null_owner_members_rejected_with_typed_error(){Assert.Throws<InvalidDataException>(()=>Verify(Good() with{Process=null!}));Assert.Throws<InvalidDataException>(()=>Verify(Good() with{Files=null!}));Assert.Throws<InvalidDataException>(()=>Verify(Good() with{Files=[null!,..Files()]}));}
 [Fact]public async Task Ownership_reader_bounds_actual_length_before_allocation_and_checks_pin()
 {var p=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));try{await File.WriteAllBytesAsync(p,new byte[1048577]);await Assert.ThrowsAsync<InvalidDataException>(()=>CaseOwnedResourceBackend.ReadOwnershipFileAsync(p,CancellationToken.None));await File.WriteAllBytesAsync(p,new byte[10]);await Assert.ThrowsAsync<InvalidDataException>(()=>CaseOwnedResourceBackend.ReadOwnershipFileAsync(p,CancellationToken.None,9));Assert.Equal(10,(await CaseOwnedResourceBackend.ReadOwnershipFileAsync(p,CancellationToken.None,10)).Length);}finally{File.Delete(p);}}
}
