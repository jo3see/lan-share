using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
namespace TetherNest;
public sealed record WifiProfile(Guid InterfaceId,string Name)
{
    public override string ToString()=>Name;
}
public sealed record WifiAssociation(string Profile, string? Ssid);
public sealed class WifiNative:IDisposable
{
    private IntPtr handle;
    public WifiNative(){Check(WlanOpenHandle(2,IntPtr.Zero,out _,out handle));}
    public void Dispose(){if(handle!=IntPtr.Zero){WlanCloseHandle(handle,IntPtr.Zero);handle=IntPtr.Zero;}}
    static void Check(uint error){if(error==5)throw new InvalidOperationException("Windows denied Wi-Fi access. Enable Location access for desktop apps in Windows Settings and retry.");if(error!=0)throw new Win32Exception((int)error);}
    public Guid[] Interfaces(){Check(WlanEnumInterfaces(handle,IntPtr.Zero,out var list));try{
        int count=Marshal.ReadInt32(list);if(count<0||count>64)throw new InvalidOperationException("Invalid Wi-Fi interface list.");
        return Enumerable.Range(0,count).Select(i=>Marshal.PtrToStructure<Guid>(list+8+i*532)).ToArray();
    }finally{WlanFreeMemory(list);}}
    public WifiProfile[] Profiles(){var result=new List<WifiProfile>();foreach(var item in Interfaces()){
        var id=item;Check(WlanGetProfileList(handle,ref id,IntPtr.Zero,out var list));try{
            int count=Marshal.ReadInt32(list);if(count<0||count>4096)throw new InvalidOperationException("Invalid Wi-Fi profile list.");
            for(int i=0;i<count;i++)result.Add(new(id,Marshal.PtrToStringUni(list+8+i*516,256)!.TrimEnd('\0')));
        }finally{WlanFreeMemory(list);}
    }return result.OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).ToArray();}
    public void RequestScan()
    {
        var interfaces=Interfaces();
        if(interfaces.Length==0)throw new InvalidOperationException("No Wi-Fi adapter is available. Turn Wi-Fi on and refresh.");
        Exception? failure=null;bool started=false;
        foreach(var item in interfaces) {var id=item;try{Check(WlanScan(handle,ref id,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero));started=true;}catch(Exception e){failure=e;}}
        if(!started)throw failure!;
    }
    public VisibleWifi[] Available()
    {
        var result=new List<VisibleWifi>(); Exception? failure=null; bool read=false;
        foreach(var item in Interfaces()) {
            var id=item;IntPtr list=IntPtr.Zero;
            try {
                Check(WlanGetAvailableNetworkList(handle,ref id,0,IntPtr.Zero,out list));read=true;
                int count=Marshal.ReadInt32(list),stride=Marshal.SizeOf<AvailableNetwork>();
                if(count<0||count>4096)throw new InvalidOperationException("Invalid available-network list.");
                for(int i=0;i<count;i++) {
                    var n=Marshal.PtrToStructure<AvailableNetwork>(list+8+i*stride);
                    if(n.SsidLength>32)throw new InvalidOperationException("Invalid network name.");
                    if(n.BssidCount==0&&(n.Flags&1)==0)continue; // Do not show remembered, absent networks.
                    var bytes=n.Ssid.Take((int)n.SsidLength).ToArray();
                    string name=bytes.Length==0?"Hidden network":DecodeSsid(bytes);
                    result.Add(new(id,Convert.ToHexString(bytes),name,(n.Flags&2)!=0&&!string.IsNullOrWhiteSpace(n.Profile)?n.Profile:null,
                        (int)Math.Min(n.Signal,100),n.Security!=0,(n.Flags&1)!=0,n.Connectable!=0));
                }
            }catch(Exception e){failure=e;}finally{if(list!=IntPtr.Zero)WlanFreeMemory(list);}
        }
        if(!read&&failure!=null)throw failure;
        return VisibleWifi.Sort(result);
    }
    public static int AvailableNetworkNativeSize => Marshal.SizeOf<AvailableNetwork>();
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct AvailableNetwork {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Profile;
        public uint SsidLength;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)]public byte[] Ssid;
        public uint BssType,BssidCount,Connectable,Reason,PhyCount;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=8)]public uint[] Phys;
        public uint MorePhys,Signal,Security,Auth,Cipher,Flags,Reserved;
    }
    [DllImport("wlanapi.dll")]static extern uint WlanScan(IntPtr handle,ref Guid id,IntPtr ssid,IntPtr ies,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern uint WlanGetAvailableNetworkList(IntPtr handle,ref Guid id,uint flags,IntPtr reserved,out IntPtr list);
    public string? Current(Guid id) => CurrentAssociation(id)?.Profile;

    public WifiAssociation? CurrentAssociation(Guid id)
    {
        const int currentConnection = 7;
        const uint invalidState = 5023;
        uint error = WlanQueryInterface(handle, ref id, currentConnection, IntPtr.Zero, out var size, out var data, out _);
        if (error == invalidState)
            return null;
        Check(error);
        try { return ReadAssociation(data, size); }
        finally { WlanFreeMemory(data); }
    }

    internal static WifiAssociation? ReadAssociation(IntPtr data, uint size)
    {
        // WLAN_CONNECTION_ATTRIBUTES begins with two 32-bit enums and a WCHAR[256] profile.
        // The first field of its WLAN_ASSOCIATION_ATTRIBUTES is a DOT11_SSID.
        const int profileOffset = 2 * sizeof(int);
        const int profileLength = 256;
        const int ssidLengthOffset = profileOffset + profileLength * sizeof(char);
        const int ssidOffset = ssidLengthOffset + sizeof(uint);
        const int connected = 1;
        const int maxSsidLength = 32;
        if (size < ssidLengthOffset)
            throw new InvalidOperationException("Incomplete Wi-Fi connection details.");
        if (Marshal.ReadInt32(data) != connected)
            return null;

        string profile = (Marshal.PtrToStringUni(data + profileOffset, profileLength) ?? "").TrimEnd('\0');
        string? ssid = null;
        if (size >= ssidOffset)
        {
            int length = Marshal.ReadInt32(data, ssidLengthOffset);
            if (length is > 0 and <= maxSsidLength && size >= (uint)(ssidOffset + length))
            {
                var bytes = new byte[length];
                Marshal.Copy(data + ssidOffset, bytes, 0, length);
                ssid = DecodeSsid(bytes);
            }
        }
        return new(profile, ssid);
    }

    private static string DecodeSsid(byte[] bytes) =>
        new string(Encoding.UTF8.GetString(bytes).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
    public bool IsAssociating(Guid id) {
        Check(WlanQueryInterface(handle,ref id,6,IntPtr.Zero,out var size,out var data,out _));
        try{return size>=4 && Marshal.ReadInt32(data) is 5 or 6 or 7;}finally{WlanFreeMemory(data);}
    }
    public void Connect(WifiProfile profile){var id=profile.InterfaceId;var parameters=new Connection{Mode=0,Profile=profile.Name,BssType=1};Check(WlanConnect(handle,ref id,ref parameters,IntPtr.Zero));}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Connection{public int Mode;[MarshalAs(UnmanagedType.LPWStr)]public string Profile;public IntPtr Ssid,BssidList;public int BssType;public uint Flags;}
    [DllImport("wlanapi.dll")]static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr handle);
    [DllImport("wlanapi.dll")]static extern uint WlanCloseHandle(IntPtr handle,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern uint WlanEnumInterfaces(IntPtr handle,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanGetProfileList(IntPtr handle,ref Guid id,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanQueryInterface(IntPtr handle,ref Guid id,int opcode,IntPtr reserved,out uint size,out IntPtr data,out int type);
    [DllImport("wlanapi.dll")]static extern uint WlanConnect(IntPtr handle,ref Guid id,ref Connection parameters,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern void WlanFreeMemory(IntPtr memory);
}
