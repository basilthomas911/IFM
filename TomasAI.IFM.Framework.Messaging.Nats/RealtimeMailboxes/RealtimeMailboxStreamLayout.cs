using TomasAI.IFM.Shared.EventModelActor;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream.RealtimeMailboxes;

/// <summary>Eight bounded physical File partitions per actor; thread identities and consumers do not change.</summary>
internal static class RealtimeMailboxStreamLayout
{
    internal const int FilePartitions = RealtimeMailboxOptions.FileStreamPartitions;
    internal static int Count(RealtimeMailboxOptions options,bool legacy=false)=>!legacy&&options.Storage==RealtimeMailboxStorage.File&&options.MaximumActorBytes>=FilePartitions?FilePartitions:1;
    internal static int Partition(RealtimeMailboxOptions options,string key,bool legacy=false)=>Count(options,legacy)==1?-1:((key[1]<='9'?key[1]-'0':key[1]-'a'+10)&(FilePartitions-1));
    internal static string ActorStream(RealtimeMailboxOptions options,string actor,int partition=-1)=>options.StreamPrefix+"_"+options.Epoch+"_"+RealtimeMailboxCodec.ActorKey(actor)+(partition<0?"":"_s"+partition);
    internal static string Stream(RealtimeMailboxOptions options,ActorThreadId identity)=>ActorStream(options,identity.Name,Partition(options,RealtimeMailboxCodec.MailboxKey(identity)));
    internal static string Subject(RealtimeMailboxOptions options,ActorThreadId identity)
    {
        var key=RealtimeMailboxCodec.MailboxKey(identity);var partition=Partition(options,key);
        return options.StreamPrefix+"."+options.Epoch+"."+RealtimeMailboxCodec.ActorKey(identity.Name)+(partition<0?"":".s"+partition)+"."+key;
    }
}
