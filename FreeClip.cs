using System;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace Orbit
{
    // FreeClip 1/2 battery service. RFCOMM channel 1, only command 01 08 (power query).
    // Wire format documented in github.com/silverpoetry/HyperEars/blob/main/docs/huawei-freebuds-protocol.md
    internal static class FreeClip
    {
        const string Lib = "ws2_32.dll";
        [DllImport(Lib)] static extern int WSAStartup(ushort version, [Out] byte[] data);
        [DllImport(Lib)] static extern int WSACleanup();
        [DllImport(Lib)] static extern int WSAGetLastError();
        [DllImport(Lib)] static extern IntPtr socket(int af, int type, int protocol);
        [DllImport(Lib)] static extern int connect(IntPtr socket, byte[] addr, int size);
        [DllImport(Lib)] static extern int ioctlsocket(IntPtr socket, uint cmd, ref uint arg);
        [DllImport(Lib)] static extern int send(IntPtr socket, byte[] bytes, int len, int flags);
        [DllImport(Lib)] static extern int recv(IntPtr socket, [Out] byte[] buf, int len, int flags);
        [DllImport(Lib)] static extern int closesocket(IntPtr socket);
        [StructLayout(LayoutKind.Sequential)] struct PollFd { public IntPtr Socket; public short Events, Returned; }
        [DllImport(Lib)] static extern int WSAPoll(ref PollFd fd, int count, int millis);
        static bool Ready(IntPtr s, short flags, int millis)
        {
            PollFd fd = new PollFd { Socket=s, Events=flags };
            return WSAPoll(ref fd,1,millis)>0 && (fd.Returned & flags)!=0;
        }
        static ushort Check(byte[] data,int start,int count)
        {
            int c=0;
            for (int i=start;i<start+count;i++)
            {
                c^=(int)data[i]<<8;
                for (int bit=0;bit<8;bit++) c=(c&0x8000)!=0 ? ((c<<1)^0x1021)&65535 : (c<<1)&65535;
            }
            return (ushort)c;
        }
        static int? Part(int value) { return value>0 && value<=100 ? (int?)value : null; }
        internal static EarPower Parse(byte[] bytes, int used)
        {
            for (int i=0;i+8<=used;i++)
            {
                if (bytes[i]!=0x5a || bytes[i+3]!=0 || bytes[i+4]!=1 || (bytes[i+5]!=8 && bytes[i+5]!=0x27)) continue;
                int length=bytes[i+1]*256+bytes[i+2];
                int end=i+3+length;
                if (length<3 || end+2>used || Check(bytes,i,end-i)!=bytes[end]*256+bytes[end+1]) continue;
                EarPower b = new EarPower { Source="FreeClip" };
                int p=i+6;
                while (p+2<=end)
                {
                    int tag=bytes[p++], n=bytes[p++];
                    if (p+n>end) { p=end+1; break; }
                    if (tag==1 && n==1 && bytes[p]<=100) b.Level=bytes[p];
                    if (tag==2 && n==3)
                    {
                        b.Left=Part(bytes[p]);
                        b.Right=Part(bytes[p+1]);
                        b.Case=Part(bytes[p+2]);
                    }
                    p+=n;
                }
                if (p==end && b.Display.HasValue) return b;
            }
            return null;
        }
        [Conditional("DIAGNOSTIC")]
        static void Trace(string eventName) { Console.WriteLine(eventName); }
        public static EarPower Query(ulong address)
        {
            if (WSAStartup(0x0202,new byte[512])!=0) return null;
            IntPtr s=new IntPtr(-1);
            try
            {
                s=socket(32,1,3); // AF_BTH SOCK_STREAM BTHPROTO_RFCOMM
                uint on=1;
                if (s==new IntPtr(-1) || ioctlsocket(s,0x8004667e,ref on)!=0) {Trace("socket "+WSAGetLastError());return null;}
                byte[] addr=new byte[30];
                addr[0]=32;
                Array.Copy(BitConverter.GetBytes(address),0,addr,2,8);
                addr[26]=1;
                int status=connect(s,addr,30);
                if (status!=0)
                {
                    int err=WSAGetLastError();
                    if (err!=10035 || !Ready(s,0x10,1800)) {Trace("connect "+err+" poll "+WSAGetLastError());return null;}
                }
                byte[] request={0x5a,0,9,0,1,8,1,0,2,0,3,0,0,0};
                ushort crc=Check(request,0,request.Length-2);
                request[12]=(byte)(crc>>8); request[13]=(byte)(crc&255);
                if (send(s,request,request.Length,0)!=request.Length) {Trace("send "+WSAGetLastError()); return null;}
                var clock=Stopwatch.StartNew();
                byte[] chunk=new byte[1024], buffer=new byte[8192]; int used=0;
                while (clock.ElapsedMilliseconds<1350 && used<buffer.Length)
                {
                    if (!Ready(s,0x100,Math.Max(1,1350-(int)clock.ElapsedMilliseconds))) break;
                    int got=recv(s,chunk,Math.Min(chunk.Length,buffer.Length-used),0);
                    if (got<=0) break;
                    Array.Copy(chunk,0,buffer,used,got); used+=got;
                    var report=Parse(buffer,used);
                    if (report!=null) return report;
                }
                Trace("response bytes "+used);
                return null;
            }
            finally
            {
                if (s!=new IntPtr(-1)) closesocket(s);
                WSACleanup();
            }
        }
    }
}
