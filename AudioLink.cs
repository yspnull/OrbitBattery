using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Orbit
{
    // Windows audio's one-shot Bluetooth profile operations. They leave pairing,
    // service configuration and the radio's other devices untouched.
    internal static class AudioLink
    {
        private const uint Reconnect = 0, Disconnect = 1;
        private const uint PropertyGet = 1, BasicSupport = 0x200;
        private const uint ClsctxAll = 23;
        private static readonly Guid AudioSet = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
        private static readonly uint PropertySize = (uint)Marshal.SizeOf(typeof(KsProperty));

        // Count only accepted requests. The caller must re-check connection state.
        public static int Switch(ulong address, bool connect)
        {
            return Visit(address, connect ? Reconnect : Disconnect, null);
        }

        public static string Probe(ulong address)
        {
            var log = new StringBuilder();
            Visit(address, null, log);
            return log.Length == 0 ? "No matching Bluetooth audio interface." : log.ToString().Trim();
        }

        private static int Visit(ulong address, uint? request, StringBuilder log)
        {
            if (address == 0 || address > 0xffffffffffffUL) return 0;
            string mac = address.ToString("X12");
            int accepted = 0;
            IMMDeviceEnumerator devices = null;
            IMMDeviceCollection endpoints = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                // eAll includes HFP capture. Keep unplugged endpoints for reconnection.
                devices.EnumAudioEndpoints(2, 1 | 8, out endpoints);
                uint count;
                endpoints.GetCount(out count);
                for (uint i = 0; i < count; ++i)
                {
                    IMMDevice endpoint = null;
                    object topologyObject = null;
                    try
                    {
                        endpoints.Item(i, out endpoint);
                        Guid iid = typeof(IDeviceTopology).GUID;
                        endpoint.Activate(ref iid, ClsctxAll, IntPtr.Zero, out topologyObject);
                        var topology = (IDeviceTopology)topologyObject;
                        uint connectors;
                        topology.GetConnectorCount(out connectors);
                        for (uint n = 0; n < connectors; ++n)
                        {
                            IConnector connector = null;
                            try
                            {
                                string adapterId;
                                topology.GetConnector(n, out connector);
                                connector.GetDeviceIdConnectedTo(out adapterId);
                                if (Matches(adapterId, mac) && seen.Add(adapterId))
                                    accepted += VisitAdapter(devices, adapterId, request, log);
                            }
                            catch (COMException) { } // Disconnected connector.
                            finally { Release(connector); }
                        }
                    }
                    catch (COMException) { } // An endpoint can disappear mid-enumeration.
                    finally { Release(topologyObject); Release(endpoint); }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log.AppendLine("Audio service: " + ex.Message);
            }
            finally { Release(endpoints); Release(devices); }
            return accepted;
        }

        private static bool Matches(string id, string mac)
        {
            if (String.IsNullOrEmpty(id)) return false;
            const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
            string token = "&" + mac + "_";
            if (id.IndexOf(@"\bthenum#", ignoreCase) >= 0)
                return id.IndexOf(token, ignoreCase) >= 0;

            // Some classic hands-free filters point to a software device. Its
            // parent in the PnP tree carries the exact address of the headset.
            int start = id.IndexOf(@"\bthhfenum#bthhfpaudio#", ignoreCase);
            if (start < 0) return false;
            int end = id.IndexOf("#{", start, StringComparison.Ordinal);
            if (end < 0) return false;
            string node = id.Substring(start + 1, end - start - 1).Replace('#', '\\');
            uint dev, parent;
            var parentId = new StringBuilder(256);
            return CM_Locate_DevNodeW(out dev, node, 0) == 0
                && CM_Get_Parent(out parent, dev, 0) == 0
                && CM_Get_Device_IDW(parent, parentId, (uint)parentId.Capacity, 0) == 0
                && parentId.ToString().StartsWith(@"BTHENUM\", ignoreCase)
                && parentId.ToString().IndexOf(token, ignoreCase) >= 0;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Locate_DevNodeW(out uint dev, string id, uint flags);
        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern uint CM_Get_Parent(out uint parent, uint dev, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Get_Device_IDW(uint dev, StringBuilder id, uint length, uint flags);

        private static int VisitAdapter(IMMDeviceEnumerator devices, string id, uint? request, StringBuilder log)
        {
            IMMDevice adapter = null;
            object controlObject = null;
            try
            {
                devices.GetDevice(id, out adapter);
                Guid iid = typeof(IKsControl).GUID;
                adapter.Activate(ref iid, ClsctxAll, IntPtr.Zero, out controlObject);
                var control = (IKsControl)controlObject;
                if (!request.HasValue)
                {
                    log.AppendLine("IKsControl: reconnect=" + Support(control, Reconnect)
                        + ", disconnect=" + Support(control, Disconnect));
                    return 0;
                }
                var property = new KsProperty { Set = AudioSet, Id = request.Value, Flags = PropertyGet };
                uint returned;
                return control.KsProperty(ref property, PropertySize, IntPtr.Zero, 0, out returned) >= 0 ? 1 : 0;
            }
            catch (Exception ex)
            {
                if (log != null) log.AppendLine("Audio adapter: " + ex.Message);
                return 0;
            }
            finally { Release(controlObject); Release(adapter); }
        }

        // KSPROPERTY_TYPE_BASICSUPPORT reads the driver's access flags. GET
        // would perform the actual operation and must never be used by Probe.
        private static string Support(IKsControl control, uint id)
        {
            var property = new KsProperty { Set = AudioSet, Id = id, Flags = BasicSupport };
            IntPtr flags = Marshal.AllocCoTaskMem(4);
            try
            {
                uint returned;
                int hr = control.KsProperty(ref property, PropertySize, flags, 4, out returned);
                if (hr < 0) return "0x" + hr.ToString("X8");
                return returned == 4 && (Marshal.ReadInt32(flags) & PropertyGet) != 0 ? "supported" : "unknown";
            }
            finally { Marshal.FreeCoTaskMem(flags); }
        }

        private static void Release(object instance)
        {
            if (instance != null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KsProperty { public Guid Set; public uint Id, Flags; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint state, out IMMDeviceCollection devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice endpoint);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            void GetCount(out uint count);
            void Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        }

        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            void GetConnectorCount(out uint count);
            void GetConnector(uint index, out IConnector connector);
        }

        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            void GetConnectorType(out int type);
            void GetDataFlow(out int flow);
            void ConnectTo(IConnector other);
            void Disconnect();
            void IsConnected(out int connected);
            void GetConnectedTo(out IConnector other);
            void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig]
            int KsProperty(ref KsProperty property, uint length, IntPtr data, uint size, out uint returned);
        }
    }
}
