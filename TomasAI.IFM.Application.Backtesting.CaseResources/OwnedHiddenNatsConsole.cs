using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
internal static class OwnedHiddenNatsConsole
{
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup{public int cb;public string? reserved,desktop,title;public int x,y,width,height,xcount,ycount,fill,flags;public short show,reserved2;public IntPtr reservedPointer,stdin,stdout,stderr;}
 [StructLayout(LayoutKind.Sequential)]struct Information{public IntPtr process,thread;public int processId,threadId;}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] static extern bool CreateProcess(string application,StringBuilder command,IntPtr pa,IntPtr ta,bool inherit,int flags,IntPtr environment,string directory,ref Startup startup,out Information information);
 [DllImport("kernel32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool CloseHandle(IntPtr handle);
 public static Process Start(string executable,string config,string directory)
 {
  if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();foreach(var text in new[]{executable,config,directory})if(!Path.IsPathFullyQualified(text)||text.Contains('"')||text.Any(char.IsControl))throw new InvalidDataException("RESOURCE.NATS.CONSOLE_ARGUMENT");
  var startup=new Startup{cb=Marshal.SizeOf<Startup>(),flags=1,show=0};var command=new StringBuilder("\""+executable+"\" -c \""+config+"\"");
  var values=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  foreach(var key in new[]{"SystemRoot","WINDIR","COMSPEC"})if(Environment.GetEnvironmentVariable(key) is{} value)values[key]=value;
  values["PATH"]=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32");
  var temporary=Path.Combine(directory,"runtime-temp");if(!Directory.Exists(temporary))throw new InvalidDataException("RESOURCE.NATS.OWNED_TEMP_REQUIRED");values["TEMP"]=temporary;values["TMP"]=temporary;
  var environment=Marshal.StringToHGlobalUni(string.Join('\0',values.Select(p=>p.Key+"="+p.Value))+"\0\0");
  try
  {
   if(!CreateProcess(executable,command,IntPtr.Zero,IntPtr.Zero,false,0x10|0x400,environment,directory,ref startup,out var info))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
   try{return Process.GetProcessById(info.processId);}finally{CloseHandle(info.thread);CloseHandle(info.process);}
  }finally{Marshal.FreeHGlobal(environment);}
 }
}
