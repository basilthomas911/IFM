using TomasAI.IFM.Research.FuturesItiHmm.HmmYear;

try
{
    if(args.Length==5&&args[0]=="--events")return HmmStages.Events(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));
    if(args.Length==5&&args[0]=="--train-hmm")return HmmStages.Train(args[1],args[2],args[3],ulong.Parse(args[4]));
    if(args.Length==5&&args[0]=="--select-hmm")return HmmStages.Select(args[1],args[2],args[3],args[4]);
    if(args.Length==6&&args[0]=="--snapshots")return ForecastStages.Snapshots(args[1],args[2],args[3],int.Parse(args[4]),int.Parse(args[5]));
    if(args.Length==6&&args[0]=="--fit")return ForecastStages.Fit(args[1],args[2],args[3],args[4],args[5]);
    if(args.Length==6&&args[0]=="--fit-kkt")return ForecastStages.Fit(args[1],args[2],args[3],args[4],args[5],true);
    if(args.Length==6&&args[0]=="--evaluate")return Evaluation.Run(args[1],args[2],args[3],args[4],args[5]);
    if(args.Length==1&&args[0]=="--self-test")return HmmStages.SelfTest();
    Console.Error.WriteLine("--events <manifest> <new-out> <shard> <shards>; --train-hmm <manifest> <event-root> <new-out> <seed>; --select-hmm <manifest> <event-root> <seed-root> <new-out>; --snapshots <manifest> <hmm> <new-out> <shard> <shards>; --fit <family> <manifest> <hmm> <clocks> <new-out>; --evaluate <manifest> <hmm> <clocks> <heads> <new-out>; --self-test");return 2;
}
catch(Exception e){Console.Error.WriteLine($"HmmYearFailed: {e}");return 1;}
