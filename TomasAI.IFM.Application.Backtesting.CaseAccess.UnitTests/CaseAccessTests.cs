using System.Text.Json;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class CaseAccessTests:IDisposable
{
    const string Db="postgres://127.0.0.1:15432/ifm_backtest_owned/ifm_rt_owned";
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-caseaccess-"+Guid.NewGuid().ToString("N"));
    static CaseAccessSubject Subject()=>new(Guid.NewGuid(),1,2,new('a',64),new('b',64));
    static CaseAccessSession Session(Action? fence=null,CaseAccessRule[]? rules=null,int counters=4096)=>new(new(1,Subject(),rules??[new("postgres-application","Connect",Db)],MaximumCounters:counters),fence??(()=>{}));
    [Fact]public async Task Actual_actuator_is_authorized_before_call_and_observed_after_completion_with_bounded_originals()
    {
        var audit=Session();var calls=0;for(var i=0;i<100;i++)Assert.Equal(7,await audit.ObserveAsync("postgres-application",Db,"Connect",(fence,ct)=>{fence();calls++;return Task.FromResult(7);}));
        var first=audit.Snapshot();Assert.Equal(100,calls);Assert.Equal(100,first.Counters.Single().Authorized);Assert.Equal(100,first.Counters.Single().Observed);Assert.Equal(2,first.OriginalReceipts.Length);Assert.False(first.CompleteNormalEffectCoverage);first.Counters[0]=first.Counters[0] with{Observed=999};Assert.Equal(100,audit.Snapshot().Counters[0].Observed);
    }
    [Fact]public void Authorization_only_backend_hook_never_invents_observed_execution(){var audit=Session();audit.Require("postgres-application",Db,"Connect");Assert.Equal(1,audit.Snapshot().Counters[0].Authorized);Assert.Equal(0,audit.Snapshot().Counters[0].Observed);}
    [Theory][InlineData("postgres://127.0.0.1:15432/development/ifm_rt_owned")][InlineData("nats://127.0.0.1:4222/DEVELOPMENT")][InlineData("https://live-provider.invalid/quotes")]
    public async Task Undeclared_database_transport_or_live_provider_is_rejected_before_actuator(string destination){var audit=Session();var calls=0;await Assert.ThrowsAsync<CaseAccessException>(()=>audit.ObserveAsync("postgres-application",destination,"Connect",(_,_)=>{calls++;return Task.FromResult(true);}));Assert.Equal(0,calls);Assert.Contains(audit.Snapshot().OriginalReceipts,r=>r.Kind=="Denied");}
    [Fact]public void Denied_credentials_or_unknown_capability_never_enter_receipts(){var audit=Session();Assert.Throws<CaseAccessException>(()=>audit.Require("passwordSecretValue","nats://user:passwordSecretValue@127.0.0.1:14222","Connect"));Assert.DoesNotContain("passwordSecretValue",JsonSerializer.Serialize(audit.Snapshot()));}
    [Fact]public void Unknown_combined_mode_is_not_silently_normalized_to_a_grant(){var audit=Session();Assert.Throws<CaseAccessException>(()=>audit.Require("postgres-application",Db,"ReadOrCreatePrivateSecret"));Assert.Equal(0,audit.Snapshot().Counters.Sum(c=>c.Authorized));}
    [Fact]public async Task Stale_owner_after_await_prevents_next_physical_effect()
    {
        var valid=true;var audit=Session(()=>{if(!valid)throw new InvalidOperationException("fixture-owner-lost");});var entered=new TaskCompletionSource();var release=new TaskCompletionSource();var effects=0;
        var task=audit.ObserveAsync("postgres-application",Db,"Connect",async(fence,ct)=>{entered.SetResult();await release.Task;fence();effects++;return 1;});await entered.Task;valid=false;release.SetResult();await Assert.ThrowsAsync<InvalidOperationException>(()=>task);Assert.Equal(0,effects);Assert.Equal(0,audit.Snapshot().Counters[0].Observed);
    }
    [Fact]public async Task Physically_completed_late_effect_stays_observed_but_cannot_report_owner_valid_success(){var valid=true;var audit=Session(()=>{if(!valid)throw new InvalidOperationException("fixture-owner-lost");});await Assert.ThrowsAsync<InvalidOperationException>(()=>audit.ObserveAsync("postgres-application",Db,"Connect",(_,_)=>{valid=false;return Task.FromResult("actual-receipt");}));Assert.Equal(1,audit.Snapshot().Counters[0].Observed);Assert.Equal(1,audit.Snapshot().Counters[0].Failed);}
    [Fact]public void Mutable_policy_array_cannot_add_a_destination_after_construction(){CaseAccessRule[] rules=[new("postgres-application","Connect",Db)];var audit=Session(rules:rules);audit.Require("postgres-application",Db,"Connect");rules[0]=rules[0] with{Destination="postgres://127.0.0.1:15432/development/admin"};Assert.Throws<CaseAccessException>(()=>audit.Require("postgres-application",rules[0].Destination,"Connect"));Assert.True(audit.Snapshot().Faulted);Assert.Throws<CaseAccessException>(()=>audit.Require("postgres-application",Db,"Connect"));}
    [Fact]public void Counter_capacity_fault_latches_and_cannot_drop_audit_then_allow_effects(){var audit=Session(counters:1);audit.Require("postgres-application",Db,"Connect");Assert.Throws<CaseAccessException>(()=>audit.Require("foreign",Db,"Connect"));Assert.True(audit.Snapshot().Faulted);Assert.Equal("ACCESS.COUNTER.CAPACITY",audit.Snapshot().FaultCode);Assert.Throws<CaseAccessException>(()=>audit.Require("postgres-application",Db,"Connect"));}
    [Fact]public void Seal_prevents_later_access_while_preserving_original_receipts(){var audit=Session();audit.Require("postgres-application",Db,"Connect");var first=audit.Snapshot().OriginalReceipts[0];audit.Seal();Assert.Throws<CaseAccessException>(()=>audit.Require("postgres-application",Db,"Connect"));Assert.Equal(first,audit.Snapshot().OriginalReceipts[0]);}
    [Fact]public async Task Actual_file_read_requires_original_hash_and_holds_readonly_lease_without_write_sharing()
    {
        Directory.CreateDirectory(root);var path=Path.Combine(root,"source.bin");var bytes=new byte[]{1,2,3,4};await File.WriteAllBytesAsync(path,bytes);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));var audit=Session(rules:[new("native-source","Read",path,Bytes:bytes.Length,Sha256:hash)]);var files=new CaseAccessFiles(audit);
        await using(var read=await files.OpenImmutableReadAsync("native-source",path)){Assert.Throws<IOException>(()=>new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite));var actual=new byte[4];Assert.Equal(4,await read.ReadAsync(actual));Assert.Equal(bytes,actual);}
        Assert.Equal(2,audit.Snapshot().Counters[0].Observed);
        Assert.Throws<IOException>(()=>new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite));
        audit.Dispose();await File.WriteAllBytesAsync(path,new byte[]{9,9,9,9});
        using var changed=Session(rules:[new("native-source","Read",path,Bytes:bytes.Length,Sha256:Convert.ToHexStringLower(SHA256.HashData(bytes)))]);
        await Assert.ThrowsAsync<CaseAccessException>(()=>new CaseAccessFiles(changed).OpenImmutableReadAsync("native-source",path));
    }
    [Fact]public async Task Actual_owned_write_is_declared_new_only_and_sibling_prefix_is_not_owned()
    {
        Directory.CreateDirectory(root);var path=Path.Combine(root,"receipt.json");var audit=Session(rules:[new("owned-file","Write",root,Descendants:true)]);var files=new CaseAccessFiles(audit);await files.WriteNewAsync("owned-file",path,new byte[]{1});await Assert.ThrowsAsync<IOException>(()=>files.WriteNewAsync("owned-file",path,new byte[]{2}));Assert.Equal(new byte[]{1},await File.ReadAllBytesAsync(path));await Assert.ThrowsAsync<CaseAccessException>(()=>files.WriteNewAsync("owned-file",root+"-foreign/receipt.json",new byte[]{1}));
    }
    [Theory][InlineData("Host=127.0.0.1;Port=15432;Database=development","runtime")][InlineData("Host=live.invalid;Port=15432;Database=owned","runtime")][InlineData("Host=127.0.0.1;Port=15432;Database=owned;Password=doNotExposeThisValue","runtime")][InlineData("Host=127.0.0.1;Port=15432;Database=owned","admin")]
    public void Actual_named_connection_guard_rejects_foreign_route_credentials_or_principal(string setting,string principal){var audit=Session();var guard=new CaseAccessPostgresSettings(audit,"owned","runtime");Assert.Throws<CaseAccessException>(()=>guard.Require("System.Data.Postgres",setting,principal));Assert.DoesNotContain("doNotExposeThisValue",JsonSerializer.Serialize(audit.Snapshot()));Assert.True(audit.Snapshot().Counters.Sum(c=>c.Denied)>0);}
    [Fact]public void Actual_named_connection_guard_records_exact_owned_destination_without_opening_a_connection(){var audit=Session();new CaseAccessPostgresSettings(audit,"ifm_backtest_owned","ifm_rt_owned").Require("System.Data.Postgres","Host=127.0.0.1;Port=15432;Database=ifm_backtest_owned;Timeout=5","ifm_rt_owned");Assert.Equal(1,audit.Snapshot().Counters[0].Authorized);Assert.Equal(0,audit.Snapshot().Counters[0].Observed);}
    [Theory][InlineData("Write")][InlineData("Provision")][InlineData("Retire")]
    public void Immutable_input_tree_cannot_be_mutated_through_a_broader_run_permission(string mode)
    {
        var inputs=Path.Combine(root,"inputs");using var audit=new CaseAccessSession(new(1,Subject(),[new("owned-file",mode,root,true)],ReadOnlyRoots:[inputs]),()=>{});
        audit.Require("owned-file",Path.Combine(root,"logs","new.log"),mode);
        var error=Assert.Throws<CaseAccessException>(()=>audit.Require("owned-file",Path.Combine(inputs,"source.json"),mode));Assert.Equal("ACCESS.FILE.IMMUTABLE_MUTATION",error.Code);Assert.Throws<CaseAccessException>(audit.RequireNoViolations);Assert.False(Directory.Exists(root));
    }
    [Fact]public async Task Exact_source_pin_wins_over_broader_tree_and_verifies_only_once()
    {
        Directory.CreateDirectory(root);var path=Path.Combine(root,"source.bin");await File.WriteAllBytesAsync(path,[1,2,3]);var sha=Convert.ToHexStringLower(SHA256.HashData([1,2,3]));
        using(var audit=Session(rules:[new("owned-file","Read",root,true),new("owned-file","Read",path,Bytes:3,Sha256:sha)]))
        {audit.Require("owned-file",path,"Read");audit.Require("owned-file",path,"Read");Assert.Single(audit.Snapshot().OriginalReceipts,r=>r.DiagnosticCode=="ACCESS.FILE.PIN_VERIFIED");Assert.Throws<IOException>(()=>new FileStream(path,FileMode.Open,FileAccess.Write));}
        await File.WriteAllBytesAsync(path,[9,9,9]);using var wrong=Session(rules:[new("owned-file","Read",root,true),new("owned-file","Read",path,Bytes:3,Sha256:sha)]);
        Assert.Equal("ACCESS.FILE.HASH_MISMATCH",Assert.Throws<CaseAccessException>(()=>wrong.Require("owned-file",path,"Read")).Code);Assert.True(wrong.Snapshot().Faulted);
    }
    [Fact]public void Conflicting_source_pins_cannot_reuse_another_capabilitys_cached_validation()
    {
        var path=Path.Combine(root,"source.bin");
        var error=Assert.Throws<CaseAccessException>(()=>Session(rules:[new("owned-file","Read",path,Bytes:3,Sha256:new('a',64)),new("native-source","Read",path,Bytes:3,Sha256:new('b',64))]));
        Assert.Equal("ACCESS.POLICY.CONFLICTING_SOURCE_PIN",error.Code);Assert.False(Directory.Exists(root));
    }
    [Fact]public void A_consumer_catching_an_access_error_cannot_turn_the_case_back_to_healthy()
    {
        using var audit=Session();try{audit.Require("unknown-job",Db,"Write");}catch(CaseAccessException){}
        Assert.True(audit.Snapshot().Faulted);Assert.Equal("ACCESS.UNDECLARED",Assert.Throws<CaseAccessException>(audit.RequireNoViolations).Code);
        Assert.Throws<CaseAccessException>(()=>audit.Require("postgres-application",Db,"Connect"));
    }
    [Fact]public async Task Starting_a_pinned_executable_is_not_permission_to_mutate_its_immutable_bytes()
    {
        Directory.CreateDirectory(root);var path=Path.Combine(root,"native.exe");await File.WriteAllBytesAsync(path,[1,2,3]);
        using var audit=Session(rules:[new("native-process","Read",path,Bytes:3,Sha256:Convert.ToHexStringLower(SHA256.HashData([1,2,3]))),new("native-process","Provision",path),new("owned-file","Write",root,true)]);
        audit.Require("native-process",path,"Provision");Assert.Single(audit.Snapshot().OriginalReceipts,r=>r.DiagnosticCode=="ACCESS.FILE.PIN_VERIFIED");
        Assert.Equal("ACCESS.FILE.IMMUTABLE_MUTATION",Assert.Throws<CaseAccessException>(()=>audit.Require("owned-file",path,"Write")).Code);Assert.Equal(new byte[]{1,2,3},await File.ReadAllBytesAsync(path));
    }
    [Fact]public void An_owned_socket_ending_is_observed_as_transport_lifecycle_not_business_success()
    {
        var route="nats://127.0.0.1:14222/runtime";using var audit=Session(rules:[new("nats-socket","Read",route)]);
        using(var lease=audit.Begin("nats-socket",route,"Read"))lease.ExpectedTermination("NatsOwnedSocketDisposed");
        var counter=Assert.Single(audit.Snapshot().Counters);Assert.Equal(1,counter.ExpectedTerminations);Assert.Equal(0,counter.Observed);Assert.Equal(0,counter.Failed);audit.RequireNoViolations();
    }
    [Fact]public void Sql_or_business_effects_cannot_claim_socket_termination_to_hide_failure()
    {
        using var audit=Session();using var lease=audit.Begin("postgres-application",Db,"Connect");
        Assert.Equal("ACCESS.LEASE.EXPECTED_TERMINATION_FORBIDDEN",Assert.Throws<CaseAccessException>(()=>lease.ExpectedTermination("NatsOwnedSocketDisposed")).Code);Assert.Throws<CaseAccessException>(audit.RequireNoViolations);
    }
    [Fact]public void Dynamic_reply_tokens_keep_exact_first_evidence_and_bounded_pattern_counters()
    {
        var route="nats://127.0.0.1:14222/runtime";using var audit=new CaseAccessSession(new(1,Subject(),[new("nats-socket","Read",route)],MaximumCounters:4,NatsRules:[new(route,"reply","_INBOX.IFM.current.>")]),()=>{});
        for(var i=0;i<10000;i++)audit.RequireNats(route,"reply","_INBOX.IFM.current."+i);
        var state=audit.Snapshot();Assert.Single(state.Counters);Assert.Single(state.OriginalReceipts);Assert.Equal(10000,state.Counters[0].Authorized);Assert.Equal("_INBOX.IFM.current.0",state.OriginalReceipts[0].OriginalResource);audit.RequireNoViolations();
        Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>audit.RequireNats(route,"reply","_INBOX.IFM.foreign.0")).Code);Assert.True(audit.Snapshot().Faulted);
    }
    [Fact]public void A_namespace_subscription_does_not_grant_arbitrary_actor_publication()
    {
        var route="nats://127.0.0.1:14222/runtime";using var audit=new CaseAccessSession(new(1,Subject(),[new("nats-socket","Read",route)],NatsRules:[new(route,"subscribe","Event.>"),new(route,"actor","Event.Portfolio.Filled.>")]),()=>{});
        audit.RequireNats(route,"subscribe","Event.>");audit.RequireNats(route,"publish","Event.Portfolio.Filled.101");audit.RequireNats(route,"deliver","Event.Portfolio.Filled.101");
        Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>audit.RequireNats(route,"publish","Event.Unknown.Submit.101")).Code);
    }
    public void Dispose(){if(Directory.Exists(root)){var full=Path.GetFullPath(root);if(!full.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(full).StartsWith("ifm-caseaccess-",StringComparison.Ordinal))throw new InvalidOperationException("unsafe fixture cleanup");Directory.Delete(full,true);}}
}
