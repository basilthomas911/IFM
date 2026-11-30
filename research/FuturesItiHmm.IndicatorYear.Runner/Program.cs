using TomasAI.IFM.Research.FuturesItiHmm.IndicatorYear;

try
{
    if(args.Length==1&&args[0]=="--self-test")return YearRunner.SelfTest();
    if(args.Length==5&&args[0]=="--replay")return YearRunner.Replay(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));
    if(args.Length==5&&args[0]=="--fit")return YearRunner.Fit(args[1],args[2],args[3],args[4]);
    if(args.Length==5&&args[0]=="--evaluate")return YearRunner.Evaluate(args[1],args[2],args[3],args[4]);
    Console.Error.WriteLine("--replay <manifest> <new-output> <shard> <shards>; --fit <G|GEMA|GADX|GBoth> <manifest> <replay-root> <new-output>; --evaluate <manifest> <replay-root> <model-root> <new-output>; --self-test");return 2;
}
catch(Exception e){Console.Error.WriteLine($"IndicatorYearFailed: {e}");return 1;}
