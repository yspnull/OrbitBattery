using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Orbit
{
    internal sealed class MouseReading
    {
        public int? Level;
        public bool Charging;
        public bool Estimated = false;
        public string Name = "G502 X PLUS";
        public string Detail = "未检测到鼠标或接收器";
        public bool Connected;
    }

    // The G502 X PLUS reports a real percentage on its HID++ vendor collection.
    // No driver changes, pairing, configuration writes, or notification setup.
    internal static class MousePower
    {
        const string Receiver = "HID#VID_046D&PID_C547&MI_02&COL02#";
        const string Wired = "HID#VID_046D&PID_C095";
        const int ReportLength = 20;
        static int nextClient = Environment.TickCount & 7;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int CM_Get_Device_Interface_List_SizeW(out int size, ref Guid type, string instanceId, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid type, string instanceId, IntPtr data, int length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll")]
        static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
        [DllImport("hid.dll")]
        static extern bool HidD_GetPreparsedData(SafeFileHandle file, out IntPtr data);
        [DllImport("hid.dll")]
        static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        struct HidCaps { public ushort Usage, Page, Input, Output, Feature; }

        static string[] Paths()
        {
            Guid type = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
            int count;
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                if (CM_Get_Device_Interface_List_SizeW(out count, ref type, null, 0) != 0 || count <= 1)
                    break;
                IntPtr data = Marshal.AllocHGlobal(checked(count * 2));
                try
                {
                    if (CM_Get_Device_Interface_ListW(ref type, null, data, count, 0) == 0)
                        return Marshal.PtrToStringUni(data, count).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                }
                finally { Marshal.FreeHGlobal(data); }
            }
            return new string[0];
        }

        static bool IsLongReport(SafeFileHandle handle)
        {
            IntPtr data;
            if (!HidD_GetPreparsedData(handle, out data)) return false;
            try
            {
                HidCaps caps;
                return HidP_GetCaps(data, out caps) == 0x110000 &&
                    caps.Page == 0xff00 && caps.Usage == 2 &&
                    caps.Input == ReportLength && caps.Output == ReportLength;
            }
            finally { HidD_FreePreparsedData(data); }
        }

        // Each handle is private to one probe. Cancel pending I/O on sleep or unplug.
        static int Transfer(FileStream stream, SafeFileHandle handle, byte[] report, bool write, int ms)
        {
            IAsyncResult result = write ? stream.BeginWrite(report, 0, report.Length, null, null)
                                        : stream.BeginRead(report, 0, report.Length, null, null);
            using (WaitHandle ready = result.AsyncWaitHandle)
            {
                if (!ready.WaitOne(ms))
                {
                    CancelIoEx(handle, IntPtr.Zero);
                    try { if (write) stream.EndWrite(result); else stream.EndRead(result); }
                    catch (OperationCanceledException) { }
                    catch (IOException) { }
                    throw new TimeoutException();
                }
                if (!write) return stream.EndRead(result);
                stream.EndWrite(result);
                return report.Length;
            }
        }

        // Only GetFeature, GetCapabilities and GetStatus are sent.
        static byte[] Query(FileStream file, SafeFileHandle handle, byte slot, byte index, int function, int parameter)
        {
            byte[] request = new byte[ReportLength];
            request[0] = 0x11;
            request[1] = slot;
            request[2] = index;
            request[3] = (byte)((function << 4) | (8 + (Interlocked.Increment(ref nextClient) & 7)));
            request[4] = (byte)(parameter >> 8);
            request[5] = (byte)(parameter & 255);
            Transfer(file, handle, request, true, 280);
            Stopwatch clock = Stopwatch.StartNew();
            byte[] reply = new byte[ReportLength];
            while (clock.ElapsedMilliseconds < 550)
            {
                int remaining = Math.Max(1, 550 - (int)clock.ElapsedMilliseconds);
                int length = Transfer(file, handle, reply, false, remaining);
                if (length == 0) throw new IOException();
                if (length != ReportLength || reply[0] != 0x11 || reply[1] != slot) continue;
                if (reply[2] == index && reply[3] == request[3]) return reply;
                if (reply[2] == 0xff && reply[3] == index && reply[4] == request[3]) throw new IOException();
            }
            throw new TimeoutException();
        }

        static MouseReading Battery(FileStream file, SafeFileHandle handle, bool wired)
        {
            byte slot = (byte)(wired ? 255 : 1);
            byte index = Query(file, handle, slot, 0, 0, 0x1004)[4];
            byte[] status = null;
            if (index > 0 && index < 0x80)
            {
                byte[] caps = Query(file, handle, slot, index, 0, 0);
                if ((caps[5] & 2) != 0) status = Query(file, handle, slot, index, 1, 0);
            }
            if (status == null)
            {
                index = Query(file, handle, slot, 0, 0, 0x1000)[4];
                if (index > 0 && index < 0x80) status = Query(file, handle, slot, index, 0, 0);
            }
            if (status == null || status[4] > 100)
                return new MouseReading { Connected = true, Detail = "鼠标未报告电量" };
            return new MouseReading {
                Connected = true, Level = status[4], Charging = status[6] == 1 || status[6] == 2,
                Detail = wired ? "USB 有线" : "LIGHTSPEED"
            };
        }

        public static MouseReading Read()
        {
            MouseReading result = new MouseReading();
            try
            {
                string[] paths = Paths();
                // When the charging cable is attached, the receiver can remain present but idle.
                foreach (bool wired in new[] { true, false })
                foreach (string path in paths)
                {
                    if (path.IndexOf(wired ? Wired : Receiver, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (wired)
                    {
                        // The cable may expose either a single collection or several.
                        // Check usage with metadata access before opening a data channel.
                        using (SafeFileHandle metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                            if (metadata.IsInvalid || !IsLongReport(metadata)) continue;
                    }
                    using (SafeFileHandle handle = CreateFileW(path, 0xc0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
                    {
                        if (handle.IsInvalid)
                        {
                            if (Marshal.GetLastWin32Error() == 5) result.Detail = "鼠标接口访问受限";
                            continue;
                        }
                        if (!IsLongReport(handle)) continue;
                        using (FileStream file = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                        {
                            result.Detail = "请移动鼠标唤醒";
                            for (int n = 0; n < 2; ++n)
                            {
                                try { return Battery(file, handle, wired); }
                                catch (TimeoutException) { }
                                catch (IOException) { }
                                catch (OperationCanceledException) { }
                                if (n == 0) Thread.Sleep(80);
                            }
                        }
                    }
                }
            }
            catch (Exception) { result.Detail = "鼠标暂时离线"; }
            return result;
        }
    }
}
