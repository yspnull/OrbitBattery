using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Orbit
{
    internal sealed class ExtraDevice
    {
        public string Id, Name, Detail, Category;
        public int? Level;
        public bool? Connected;
        public bool IsMouse;
        public ulong Address;
    }

    // Only read the Windows device property store. No discovery or connection requests.
    internal static class Extras
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Key
        {
            public Guid Group;
            public uint Id, Store;
            public IntPtr Locale;
            public Key(string group, uint id) : this() { Group = new Guid(group); Id = id; }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Prop
        {
            public Key Key;
            public uint Type, Size;
            public IntPtr Data;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Filter { public int Operator; public Prop Property; }
        [StructLayout(LayoutKind.Sequential)]
        struct Device { public int Type; public IntPtr Id; public int Count; public IntPtr Props; }

        [DllImport("cfgmgr32.dll", ExactSpelling=true)]
        static extern int DevGetObjects(int type, int flags, int keyCount, [In] Key[] keys,
            int filterCount, ref Filter filter, out int count, out IntPtr objects);
        [DllImport("cfgmgr32.dll", ExactSpelling=true)]
        static extern void DevFreeObjects(int count, IntPtr objects);
        [DllImport("cfgmgr32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
        static extern int DevGetObjectProperties(int type, string id, int flags, int keyCount,
            [In] Key[] keys, out int count, out IntPtr properties);
        [DllImport("cfgmgr32.dll", ExactSpelling=true)]
        static extern void DevFreeObjectProperties(int count, IntPtr properties);

        const int Container = 2, DeviceNode = 3, Exists = 1;
        const string Battery = "104ea319-6ee2-4701-bd47-8ddbf425bbe5";
        const string ContainerInfo = "78c34fc8-104a-4aca-9ea4-524d52996e57";
        static readonly Key Level = new Key(Battery, 2), Updated = new Key(Battery, 7);
        static readonly Key ContainerId = new Key("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        static readonly Key Name = new Key("b725f130-47ef-101a-a5f1-02608c9eebac", 10);
        static readonly Key Address = new Key("2bd67d8b-8beb-48d5-87e0-6cda3428040a", 1);
        static readonly Key Category = new Key(ContainerInfo, 90), Connected = new Key(ContainerInfo, 55);
        static readonly Key Present = new Key("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 5);
        static readonly Key AepId = new Key("3b2ce006-5e61-4fde-bab8-9b8aac9b26df",8);
        static readonly Key AepConnected = new Key("a35996ab-11cf-4935-8b61-a6761081ecdf",7);
        static readonly Key Flags = new Key("2bd67d8b-8beb-48d5-87e0-6cda3428040a",3);
        static readonly Key[] DeviceKeys = { Level, Updated, ContainerId, Name, Address, Category, Present, AepId, Flags };
        static readonly Key[] ContainerKeys = { Connected, Category, Name };
        static readonly Guid Computer = new Guid("00000000-0000-0000-ffff-ffffffffffff");

        // Copy supported values before releasing the native results, including MULTI_SZ categories.
        static Dictionary<Key, object> Values(int count, IntPtr props)
        {
            var result = new Dictionary<Key, object>();
            for (int i = 0; i < count; i++)
            {
                var p = (Prop)Marshal.PtrToStructure(IntPtr.Add(props, i * Marshal.SizeOf(typeof(Prop))), typeof(Prop));
                if (p.Data == IntPtr.Zero) continue;
                object value;
                if (p.Type == 3 && p.Size == 1) value = (int)Marshal.ReadByte(p.Data);
                else if (p.Type == 7 && p.Size == 4) value = Marshal.ReadInt32(p.Data);
                else if (p.Type == 0x0d && p.Size == 16) value = Marshal.PtrToStructure(p.Data, typeof(Guid));
                else if (p.Type == 0x10 && p.Size == 8) value = Marshal.ReadInt64(p.Data);
                else if (p.Type == 0x11 && p.Size == 1) value = Marshal.ReadByte(p.Data) != 0;
                else if ((p.Type == 0x12 || p.Type == 0x2012) && p.Size <= 8192)
                    value = Marshal.PtrToStringUni(p.Data, (int)p.Size / 2).TrimEnd('\0').Replace('\0', ' ').Trim();
                else continue;
                var key = p.Key;
                key.Locale = IntPtr.Zero;
                result[key] = value;
            }
            return result;
        }

        static T Get<T>(Dictionary<Key, object> values, Key key)
        {
            object x;
            return values.TryGetValue(key, out x) && x is T ? (T)x : default(T);
        }

        static Dictionary<Key, object> Properties(int type,string id,Key[] keys)
        {
            int count;
            IntPtr props;
            if (DevGetObjectProperties(type, id, 0, keys.Length, keys,
                                       out count, out props) < 0 || props == IntPtr.Zero)
                return new Dictionary<Key, object>();
            try { return Values(count, props); }
            finally { DevFreeObjectProperties(count, props); }
        }

        public static List<ExtraDevice> Read()
        {
            var results = new Dictionary<Guid, ExtraDevice>();
            var timestamps = new Dictionary<Guid, long>();
            int count;
            IntPtr objects;
            // Finding the battery property across all buses also covers USB/HID and microphone nodes.
            var filter = new Filter { Operator = Exists, Property = new Prop { Key = Level } };
            if (DevGetObjects(DeviceNode, 0, DeviceKeys.Length, DeviceKeys, 1, ref filter,
                              out count, out objects) < 0 || objects == IntPtr.Zero)
                return new List<ExtraDevice>();
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var device = (Device)Marshal.PtrToStructure(IntPtr.Add(objects, i * Marshal.SizeOf(typeof(Device))), typeof(Device));
                    var node = Values(device.Count, device.Props);
                    var id = Get<Guid>(node, ContainerId);
                    var level = Get<int?>(node, Level);
                    if (id == Computer || id == Guid.Empty || !level.HasValue || level > 100 || Get<bool?>(node, Present) == false)
                        continue;
                    long stamp = Get<long>(node, Updated);
                    if (stamp < 1 || stamp > DateTime.UtcNow.AddMinutes(5).ToFileTimeUtc()) stamp = 0;
                    if (timestamps.ContainsKey(id) && timestamps[id] >= stamp) continue;
                    var group = Properties(Container,id.ToString("B"),ContainerKeys);
                    string name = Get<string>(group, Name);
                    if (String.IsNullOrWhiteSpace(name)) name = Get<string>(node, Name);
                    if (String.IsNullOrWhiteSpace(name)) continue;
                    string category = Get<string>(group, Category) ?? Get<string>(node, Category) ?? "";
                    bool? connected = Get<bool?>(group, Connected);
                    string endpoint=Get<string>(node,AepId);
                    if(!String.IsNullOrEmpty(endpoint) && endpoint.StartsWith("BluetoothLE#",StringComparison.OrdinalIgnoreCase))
                    {
                        // The LE radio and the device container can report a transition at different times.
                        bool? direct=Get<bool?>(Properties(5,endpoint,new[]{AepConnected}),AepConnected);
                        if(direct==true || (Get<int>(node,Flags)&0x01000000)!=0) connected=true;
                        else if(connected==null) connected=direct;
                    }
                    string detail = connected == true ? "Windows 上报" : "Windows 缓存";
                    if (stamp != 0) detail += " · " + DateTime.FromFileTime(stamp).ToString("MM-dd HH:mm");
                    string addr = (Get<string>(node, Address) ?? "").Replace(":", "").Replace("-", "");
                    ulong address;
                    if (addr.Length != 12 || !UInt64.TryParse(addr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address))
                        address = 0;
                    results[id] = new ExtraDevice {
                        Id = "pnp-" + id.ToString("N"), Name = name, Level = level, Detail = detail, Category=category,
                        IsMouse = Regex.IsMatch(category + " " + name, @"mouse|鼠标|滑鼠", RegexOptions.IgnoreCase),
                        Connected = connected, Address = address
                    };
                    timestamps[id] = stamp;
                }
            }
            finally { DevFreeObjects(count, objects); }
            return results.Values.OrderByDescending(x => x.Connected == true).ThenBy(x => x.Name).ToList();
        }
    }
}
