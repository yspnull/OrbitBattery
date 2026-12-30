using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace Orbit
{
    internal sealed class Headset
    {
        public ulong Address;
        public string Name;
        public bool Connected;
        public long LastUsed;
        public bool IsClip
        {
            get { return Regex.IsMatch(Name, @"^\s*(HUAWEI\s*)?FreeClip\s*2?\s*$", RegexOptions.IgnoreCase); }
        }
    }
    internal sealed class EarPower
    {
        public int? Level, Left, Right, Case;
        public string Source;
        public DateTime Time = DateTime.Now;
        public int? Display { get { return (Left.HasValue && Right.HasValue) ? Math.Min(Left.Value, Right.Value) : Left ?? Right ?? Level; } }
    }

    // Paired classic audio devices only. The search uses the local cache, never a discovery inquiry.
    internal static class Devices
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Search
        {
            public int Size, Authenticated, Remembered, Unknown, Connected, Inquiry;
            public byte Timeout;
            public IntPtr Radio;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Stamp
        {
            public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
            public long SortKey { get { return ((((long)Year*13+Month)*32+Day)*24+Hour)*60+Minute; } }
        }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Info
        {
            public int Size;
            public ulong Address;
            public uint Class;
            public int Connected, Remembered, Authenticated;
            public Stamp Seen, Used;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=248)] public string Name;
        }
        [DllImport("BluetoothApis.dll",SetLastError=true)] static extern IntPtr BluetoothFindFirstDevice(ref Search args, ref Info info);
        [DllImport("BluetoothApis.dll",SetLastError=true)] static extern bool BluetoothFindNextDevice(IntPtr search, ref Info info);
        [DllImport("BluetoothApis.dll")] static extern bool BluetoothFindDeviceClose(IntPtr search);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int len, uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid guid; public uint id; }
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint node, ref Key key, out uint type, [Out] byte[] data, ref int len, uint flags);
        static string[] Nodes(string filter)
        {
            int length;
            const uint flags = 0x101; // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
            if (CM_Get_Device_ID_List_SizeW(out length,filter,flags) != 0 || length < 2 || length > 1000000) return new string[0];
            var chars = new char[length];
            if (CM_Get_Device_ID_ListW(filter,chars,length,flags) != 0) return new string[0];
            return new string(chars).Split(new char[]{'\0'},StringSplitOptions.RemoveEmptyEntries);
        }
        public static List<Headset> ListAudio()
        {
            var args = new Search { Size=Marshal.SizeOf(typeof(Search)), Authenticated=1, Remembered=1, Connected=1 };
            var info = new Info { Size=Marshal.SizeOf(typeof(Info)) };
            var list = new List<Headset>();
            var search = BluetoothFindFirstDevice(ref args, ref info);
#if DIAGNOSTIC
            Console.WriteLine("Search handle={0} status={1} size={2} args={3}",search,Marshal.GetLastWin32Error(),info.Size,args.Size);
#endif
            if (search==IntPtr.Zero) return list;
            try
            {
                var profiles = Nodes("BTHENUM").Where(id => Regex.IsMatch(id,@"^BTHENUM\\\{0000(110b|111e|1108)-",RegexOptions.IgnoreCase)).ToArray();
                do
                {
#if DIAGNOSTIC
                    Console.WriteLine("entry {0} auth={1} con={2} cod={3:X} profiles={4}",info.Name,info.Authenticated,info.Connected,info.Class,profiles.Length);
#endif
                    if (info.Address==0 || info.Authenticated==0 || String.IsNullOrWhiteSpace(info.Name)) continue;
                    string addr = info.Address.ToString("X12");
                    if (!profiles.Any(id => id.IndexOf(addr, StringComparison.OrdinalIgnoreCase)>=0) && (info.Class & 0x1f00)!=0x0400) continue;
                    if (list.Any(x => x.Address==info.Address)) continue;
                    list.Add(new Headset { Address=info.Address, Name=info.Name, Connected=info.Connected!=0, LastUsed=info.Used.SortKey });
                } while (BluetoothFindNextDevice(search, ref info));
            } finally { BluetoothFindDeviceClose(search); }
            return list.OrderByDescending(x=>x.Connected).ThenByDescending(x=>x.LastUsed).ThenBy(x=>x.Name).ToList();
        }
        public static EarPower Read(Headset headset)
        {
            if (headset==null || !headset.Connected) return null;
            if (headset.IsClip)
            {
                try
                {
                    var value=FreeClip.Query(headset.Address);
                    if (value!=null && value.Display.HasValue) return value;
                }
                catch (Exception e) { Debug.WriteLine(e.Message); }
            }
            string address = headset.Address.ToString("X12");
            var key = new Key { guid=new Guid("104ea319-6ee2-4701-bd47-8ddbf425bbe5"), id=2 };
            foreach (var filter in new[]{"BTHENUM","BTHHFENUM","BTHLE","BTHLEDEVICE"})
            foreach (var id in Nodes(filter))
            {
                if (id.IndexOf(address,StringComparison.OrdinalIgnoreCase)<0) continue;
                uint node,type;
                if (CM_Locate_DevNodeW(out node,id,0)!=0) continue;
                byte[] data = new byte[4]; int len=data.Length;
                if (CM_Get_DevNode_PropertyW(node,ref key,out type,data,ref len,0)==0 && type==3 && len==1 && data[0]<=100)
                    return new EarPower { Level=data[0], Source="Windows" };
            }
            return null;
        }
    }
}
