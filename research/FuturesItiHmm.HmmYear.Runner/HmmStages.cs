using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.HmmYear;

public static class HmmStages
{
    public static int Events(string manifestPath,string output,int shard,int shards)
    {
        var manifest=Io.Manifest(manifestPath);if(shards<1||shard<0||shard>=shards)throw new ArgumentException("Invalid shard.");Io.NewOutput(output);
        Io.Write(Path.Combine(output,"event-lock.json"),new{Schema="HmmYearEventLock/v1",ManifestHash=MarketReplay.Hash(manifestPath),shard,shards,ResearchOnly=true,ToolAssemblySha256=MarketReplay.Hash(typeof(HmmStages).Assembly.Location)});
        foreach(var s in manifest.Sessions.Where((s,i)=>i%shards==shard))
        {
            Io.CheckSource(manifest,s);var r=Io.Replay(manifest,s);
            if(r.Waves.Any(w=>w.Reason=="IncompleteHistory"))throw new InvalidDataException("Qualified session no longer reaches cutoff.");
            var events=r.Events.Select(e=>new NativeObservation(e.Id,e.Session,e.Segment,e.AtNs,e.CanonicalEvent,e.Direction,e.Raw,e.Mask,e.Context)).ToArray();
            Io.Write(Path.Combine(output,$"events-{s.Date:yyyy-MM-dd}.json"),new NativeDay("HmmYearEvents/v1",s.Date,s.Role,r.TickHash,r.WarmupHash,r.SourceRows,r.InitializationSeeds,events,r.Waves.ToArray()));
            Console.WriteLine($"Native {s.Date:yyyy-MM-dd} {s.Role}: {r.SourceRows} ticks, {events.Length} accepted events; seeds excluded {r.InitializationSeeds}.");
        }
        return 0;
    }
    public static int Train(string manifestPath,string eventRoot,string output,ulong seed)
    {
        if(seed is not(11 or 29 or 47))throw new ArgumentException("Frozen seed set is 11,29,47.");var m=Io.Manifest(manifestPath);Io.NewOutput(output);
        var days=Io.EventDays(m,eventRoot,["HmmTraining"]);var segments=Io.Segments(m,days,"HmmTraining");var dates=m.Sessions.Where(s=>s.Role=="HmmTraining").Select(s=>s.Date).ToArray();
        Io.Write(Path.Combine(output,"training-lock.json"),new{Schema="HmmYearTrainingLock/v1",ManifestHash=MarketReplay.Hash(manifestPath),Seed=seed,TrainingDates=dates,
            Observations=segments.Sum(s=>s.Count),K=3,D=7,Options=new HmmTrainingOptions(),Selection="Training penalized objective only",HeadOrValidationOpened=false,ToolAssemblySha256=MarketReplay.Hash(typeof(HmmStages).Assembly.Location)});
        Console.WriteLine($"HMM seed {seed}: fitting {segments.Sum(s=>s.Count)} actual events/{segments.Count} session segments; default200 iterations, no future data.");
        var fit=HmmTrainer.Fit(segments,3,new HmmTrainingOptions(),[seed]);var attempt=fit.Attempts.Single();
        var artifact=new SeedArtifact("HmmYearSeed/v1",seed,MarketReplay.Hash(manifestPath),dates.Select(d=>d.ToString("yyyy-MM-dd")).ToArray(),Io.EventHashes(eventRoot,dates),fit.ObservationCount,
            fit.Standardizer.Means.ToArray(),fit.Standardizer.Scales.ToArray(),fit.Options,attempt with{Model=null},fit.Model is null?null:ParameterData.From(fit.Model),Environment.Version.ToString());
        Io.Write(Path.Combine(output,"seed.json"),artifact);
        Console.WriteLine($"HMM seed {seed}: {attempt.Status}; iterations {attempt.Trace.Count-1}; final training J {attempt.Trace.LastOrDefault()?.Objective:G17}.");return fit.Model is null?3:0;
    }
    public static int Select(string manifestPath,string eventRoot,string seedRoot,string output)
    {
        var m=Io.Manifest(manifestPath);Io.NewOutput(output);var seeds=Directory.EnumerateFiles(seedRoot,"seed.json",SearchOption.AllDirectories).Select(Io.Read<SeedArtifact>).OrderBy(a=>a.Seed).ToArray();
        if(!seeds.Select(s=>s.Seed).SequenceEqual(new ulong[]{11,29,47})||seeds.Any(s=>s.Schema!="HmmYearSeed/v1"||s.ManifestHash!=MarketReplay.Hash(manifestPath)))throw new InvalidDataException("All three frozen seed attempts required.");
        var expectedDates=m.Sessions.Where(s=>s.Role=="HmmTraining").Select(s=>s.Date.ToString("yyyy-MM-dd")).ToArray();
        var expectedHashes=Io.EventHashes(eventRoot,m.Sessions.Where(s=>s.Role=="HmmTraining").Select(s=>s.Date));
        var prefix=Io.EventDays(m,eventRoot,["HmmTraining"]);var rawPrefix=Io.Segments(m,prefix,"HmmTraining");var standardizer=HmmStandardizer.Fit(rawPrefix);var n=rawPrefix.Sum(s=>s.Count);
        foreach(var seed in seeds)
            if(!seed.TrainingDates.SequenceEqual(expectedDates)||!seed.EventHashes.SequenceEqual(expectedHashes)||seed.ObservationCount!=n
                ||!seed.Means.SequenceEqual(standardizer.Means)||!seed.Scales.SequenceEqual(standardizer.Scales)||seed.Options!=new HmmTrainingOptions())
                throw new InvalidDataException("Mixed/stale seed prefix, event hashes, transforms, count or options.");
        SeedArtifact? best=null;foreach(var a in seeds.Where(s=>s.Attempt.Status==HmmTrainingStatus.Converged&&s.Parameters is not null))
        {
            if(best is null){best=a;continue;}var difference=a.Attempt.Trace[^1].Objective/a.ObservationCount-best.Attempt.Trace[^1].Objective/best.ObservationCount;
            if(difference>1e-10||Math.Abs(difference)<=1e-10&&a.Seed<best.Seed)best=a;
        }
        Io.Write(Path.Combine(output,"seed-selection.json"),new{Status=best is null?"ModelFitFailed":"Selected",SelectedSeed=best?.Seed,
            Attempts=seeds.Select(s=>new{s.Seed,s.Attempt.Status,Iterations=s.Attempt.Trace.Count-1,FinalJ=s.Attempt.Trace.LastOrDefault()?.Objective,PerEventJ=s.Attempt.Trace.LastOrDefault()?.Objective/s.ObservationCount}),
            Criterion="Highest converged training MAP objective per event; epsilon1e-10 then smallerseed; no held-out selection"});
        if(best is null){Console.Error.WriteLine("ModelFitFailed: no converged seed within frozen defaults; no cap extension.");return 3;}
        var days=Io.EventDays(m,eventRoot,["HmmTraining"]);var raw=Io.Segments(m,days,"HmmTraining");
        HmmObservation Standardize(HmmObservation o)=>new(o.EventSymbol,o.ContextSymbol,o.Continuous.Select((v,d)=>o.Observed[d]?(v-best.Means[d])/best.Scales[d]:double.NaN).ToArray(),o.Observed.ToArray());
        var transformed=raw.Select(s=>(IReadOnlyList<HmmObservation>)s.Select(Standardize).ToArray()).ToArray();
        var counts=HmmBaumWelch.Expectation(best.Parameters!.Model(),transformed);var omega=Enumerable.Range(0,3).Select(j=>(counts.Occupancy(j)+1)/(best.ObservationCount+3)).ToArray();
        var artifact=new HmmArtifact("HmmYearModel/v1",best.Seed,best.ManifestHash,best.TrainingDates,best.EventHashes,best.ObservationCount,best.Means,best.Scales,best.Parameters,omega,best.Runtime,
            "Converged seed selected on training MAP/event only; omega final TRAINING forward/backward gamma occupancy+1 over N+3");
        Io.Write(Path.Combine(output,"hmm.json"),artifact);Console.WriteLine($"Frozen HMM selected seed {best.Seed}, {best.ObservationCount} training events, omega [{string.Join(',',omega)}].");return 0;
    }
    public static int SelfTest()
    {
        var p=new HmmParameters([.5,.5],[[.8,.2],[.2,.8]],[[.5,.1,.1,.1,.1,.1],[.1,.5,.1,.1,.1,.1]]);
        var f=new HmmForwardFilter(p);var a=f.Observe(new(0));if(Math.Abs(a.Alpha[0]-5.0/6)>1e-12)throw new Exception("Forward scalar fixture failed.");
        if(f.ObservationCount!=1)throw new Exception("Native-only clock fixture failed.");
        var matrix=new HmmParameters([.3,.4,.3],[[.8,.1,.1],[.1,.8,.1],[.1,.1,.8]],Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(1.0/6,6).ToArray()).ToArray(),
            Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(.2,5).ToArray()).ToArray(),Enumerable.Range(0,3).Select(_=>new double[7]).ToArray(),Enumerable.Range(0,3).Select(_=>Enumerable.Repeat(1.0,7).ToArray()).ToArray());
        var seed=new SeedArtifact("HmmYearSeed/v1",11,new string('a',64),["2025-11-03"],["events|hash"],1,[0],[1],new(),
            new(11,HmmTrainingStatus.Converged,null,[],[],null),ParameterData.From(matrix),Environment.Version.ToString());
        var json=System.Text.Json.JsonSerializer.Serialize(seed,Io.Json);
        var loaded=System.Text.Json.JsonSerializer.Deserialize<SeedArtifact>(json,Io.Json)!;
        if(loaded.Attempt.Status!=HmmTrainingStatus.Converged||loaded.Parameters is null)throw new Exception("Seed artifact roundtrip failed.");
        var observation=new HmmObservation(0,0,new double[7],Enumerable.Repeat(true,7).ToArray());
        var before=new HmmForwardFilter(matrix).Observe(observation);var after=new HmmForwardFilter(loaded.Parameters.Model()).Observe(observation);
        if(before.Alpha.Zip(after.Alpha,(a,b)=>Math.Abs(a-b)).Max()>1e-12)throw new Exception("Seed parameter/forward roundtrip failed.");
        Evaluation.SelfTest();
        KktSolver.SelfTest();
        Console.WriteLine("HMM year stage self-test passed; core numerics unchanged.");return 0;
    }
}
