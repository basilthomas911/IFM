using System.Security.Cryptography;
using System.Text.Json;

namespace Ifm.InMemoryCSharp;

/// <summary>Reads explicitly selected independently frozen inputs. Never derives expected pins from actual files.</summary>
public sealed class FrozenProfile:IDisposable
{
    readonly JsonDocument document;readonly JsonElement selected;
    public string ProfileSha256{get;}
    public FrozenProfile(string path,string casePath):this(path,casePath,true){}
    public FrozenProfile(string path,string casePath,bool verifyRuntimeReferences)
    {
        var info=new FileInfo(path);if(info.Length is <1 or >1024*1024)throw new InvalidDataException("IM.PROFILE.BOUNDS");
        var bytes=File.ReadAllBytes(path);ProfileSha256=Convert.ToHexStringLower(SHA256.HashData(bytes));document=JsonDocument.Parse(bytes);
        var root=document.RootElement;
        if(root.GetProperty("schema").GetString()!="IFM.InMemoryCSharp.FrozenProfile.v1"||root.GetProperty("developmentAllowed").GetBoolean()||root.GetProperty("liveBrokerAllowed").GetBoolean())
            throw new InvalidDataException("IM.PROFILE.ISOLATION_REQUIRED");
        selected=root.GetProperty("cases").EnumerateArray().Single(c=>SamePath(c.GetProperty("case").GetProperty("path").GetString()!,casePath));
        Verify(selected.GetProperty("oracle"));
        foreach(var pin in root.GetProperty("referenceModules").EnumerateArray().Where(_=>verifyRuntimeReferences))
        {
            var name=Path.GetFileNameWithoutExtension(pin.GetProperty("path").GetString()!);
            var actual=AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a=>a.GetName().Name==name);
            if(actual is not null&&!string.IsNullOrEmpty(actual.Location))VerifyBytes(actual.Location,pin);
        }
    }
    public InputPin CasePin=>Pin(selected.GetProperty("case"));
    public InputPin Input(string fileName)=>Pin(selected.GetProperty("preparedInputs").EnumerateArray().Single(p=>Path.GetFileName(p.GetProperty("path").GetString())==fileName));
    static InputPin Pin(JsonElement value)=>new(value.GetProperty("path").GetString()!,value.GetProperty("sha256").GetString()!,value.GetProperty("bytes").GetInt64());
    static bool SamePath(string a,string b)=>Path.GetFullPath(a).Equals(Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    static void Verify(JsonElement pin)=>VerifyBytes(pin.GetProperty("path").GetString()!,pin);
    static void VerifyBytes(string path,JsonElement pin)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length!=pin.GetProperty("bytes").GetInt64()||Convert.ToHexStringLower(SHA256.HashData(file))!=pin.GetProperty("sha256").GetString())
            throw new InvalidDataException("IM.PROFILE.PIN_MISMATCH:"+Path.GetFileName(path));
    }
    public void Dispose()=>document.Dispose();
}
