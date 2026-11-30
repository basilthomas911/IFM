using TomasAI.IFM.Research.FuturesItiHmm.Ablation;

if(args.Length!=4||!Enum.TryParse<AblationVariant>(args[0],false,out var variant)||!Enum.IsDefined(variant))
{Console.Error.WriteLine("Usage: <G|GEMA|GADX|GBoth> <snapshot-directory> <experiment.json> <new-output-directory>");return 2;}
try{return AblationRunner.Run(variant,args[1],args[2],args[3]);}
catch(Exception e){Console.Error.WriteLine($"AblationFailed: {e}");return 1;}
