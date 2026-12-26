using System.ComponentModel;using System.Runtime.InteropServices;
static class NativePortOwner
{
 [DllImport("iphlpapi.dll",SetLastError=true)]static extern uint GetExtendedTcpTable(IntPtr table,ref uint size,bool order,uint family,uint tableClass,uint reserved);
 public static int[] Listeners(int port)
 {
  if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Owned private fixture listener qualification is Windows only");
  uint size=0;var result=GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);if(result!=122&&result!=0)throw new Win32Exception((int)result);if(size<4||size>1048576)throw new InvalidDataException("Bounded TCP ownership table required");var memory=Marshal.AllocHGlobal((int)size);
  try{result=GetExtendedTcpTable(memory,ref size,false,2,3,0);if(result!=0)throw new Win32Exception((int)result);var count=Marshal.ReadInt32(memory);if(count<0||count>(size-4)/24)throw new InvalidDataException("TCP ownership table count invalid");var owners=new List<int>();for(int i=0;i<count;i++){var row=IntPtr.Add(memory,4+i*24);var raw=(uint)Marshal.ReadInt32(row,8);var actual=(int)(((raw&255)<<8)|((raw>>8)&255));if(actual==port)owners.Add(Marshal.ReadInt32(row,20));}return owners.Distinct().ToArray();}finally{Marshal.FreeHGlobal(memory);}
 }
}
