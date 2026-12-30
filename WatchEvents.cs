using System;
using System.Diagnostics;
using System.Threading;
using Windows.Devices.Enumeration;

namespace Orbit
{
    // Watch only local PnP records. No radio scanning, device I/O or connection requests.
    internal sealed class WatchEvents : IDisposable
    {
        volatile Action onChange;
        DeviceWatcher containers, bluetooth;
        public bool Active { get { return containers != null && bluetooth != null; } }

        public WatchEvents(Action changed)
        {
            onChange = changed;
            try
            {
                containers = Subscribe("", new[] {"System.Devices.Connected"}, DeviceInformationKind.DeviceContainer);
                bluetooth = Subscribe("System.Devices.ClassGuid:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\"",
                    new[] {"{104ea319-6ee2-4701-bd47-8ddbf425bbe5} 2", "{104ea319-6ee2-4701-bd47-8ddbf425bbe5} 7",
                           "{2bd67d8b-8beb-48d5-87e0-6cda3428040a} 3"}, DeviceInformationKind.Device);
            }
            catch (Exception ex) { Debug.WriteLine(ex); Dispose(); }
        }

        DeviceWatcher Subscribe(string filter, string[] keys, DeviceInformationKind kind)
        {
            var q = DeviceInformation.CreateWatcher(filter, keys, kind);
            // One wakeup per initial enumeration instead of one per existing device.
            int ready = 0;
            q.Added += (s,v) => { if (Volatile.Read(ref ready) != 0) Signal(); };
            q.Removed += (s,v) => Signal();
            q.Updated += (s,v) => Signal();
            q.EnumerationCompleted += (s,v) => { Volatile.Write(ref ready, 1); Signal(); };
            q.Start();
            return q;
        }

        void Signal()
        {
            try { var notify = onChange; if (notify != null) notify(); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }

        static void Stop(DeviceWatcher q)
        {
            if (q == null) return;
            try { q.Stop(); } catch (Exception ex) { Debug.WriteLine(ex); }
        }

        public void Dispose()
        {
            onChange = null;
            Stop(containers);
            Stop(bluetooth);
            containers = bluetooth = null;
        }
    }
}
