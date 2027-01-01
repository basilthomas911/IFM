namespace TomasAI.IFM.Application.Backtesting.CaseBindings;
/// <summary>Required by owned preparation; called before and after each physical await. Content reads use immutable SHA identities, never ambient CAS paths.</summary>
public sealed class ReplayMaterializationAccess(Action<string,string,string> require)
{
 public void File(string path,string mode)=>require("owned-file",Path.GetFullPath(path),mode);
 public void Content(string sha256,long bytes)=>require("accepted-content","sha256:"+sha256+":"+bytes.ToString(System.Globalization.CultureInfo.InvariantCulture),"Read");
}
