using System;
using System.Linq;
using System.Threading;

namespace Orbit
{
    internal static class Control
    {
        // Always re-check the explicit target, including a click made while a background refresh was in flight.
        public static bool Request(ulong address, bool connect)
        {
            var device=Devices.ListAudio().FirstOrDefault(x=>x.Address==address);
            if (device==null) return false;
            if (device.Connected==connect) return true;
            int submitted=AudioLink.Switch(address,connect);
#if LINK_TEST
            Console.WriteLine("  {0:T} requests accepted: {1}",DateTime.Now,submitted);
#endif
            int attempts = submitted>0 ? (connect ? 32 : 18) : 4;
            for (int i=0;i<attempts;i++)
            {
                Thread.Sleep(350);
                device=Devices.ListAudio().FirstOrDefault(x=>x.Address==address);
                if (device!=null && device.Connected==connect) return true;
            }
            return false;
        }
    }
}
