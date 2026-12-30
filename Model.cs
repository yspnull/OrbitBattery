using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Orbit
{
    internal sealed class Preferences
    {
        readonly string Folder,FileName;
        public Preferences(string dir=null)
        {
            Folder=dir??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OrbitBattery");
            FileName=Path.Combine(Folder,"prefs.txt");
        }
        public int Size=1;
        public double X=Double.NaN,Y=Double.NaN;
        public ulong Audio;
        public string Pin="logitech";
        public double Scale { get { return new[]{28.0/64,36.0/64,46.0/64}[Size]; } }
        public void Load()
        {
            try
            {
                var v=File.ReadAllLines(FileName);
                if(v.Length<5) return;
                Size=Math.Max(0,Math.Min(2,Int32.Parse(v[0])));
                X=Double.Parse(v[1],CultureInfo.InvariantCulture);
                Y=Double.Parse(v[2],CultureInfo.InvariantCulture);
                if(Double.IsInfinity(X) || Math.Abs(X)>100000)X=Double.NaN;
                if(Double.IsInfinity(Y) || Math.Abs(Y)>100000)Y=Double.NaN;
                Audio=UInt64.Parse(v[3]);
                Pin=v[4];
            } catch { }
        }
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(FileName,new[]{Size.ToString(),X.ToString(CultureInfo.InvariantCulture),Y.ToString(CultureInfo.InvariantCulture),Audio.ToString(),Pin});
            } catch { }
        }
    }

    internal sealed class Item
    {
        public string Id,Name,Kind,Detail;
        public int? Level,Left,Right;
        public bool Online;
        public ulong Address;
        public string Color { get { return Kind=="Keyboard" ? "Orchid" : Kind=="Mic" ? "Berry" : Address==0 ? "Iris" : "Mint"; } }
        public string Charge { get { return Online && Level.HasValue ? Level+"%" : "—"; } }
        public bool Split { get { return Online && Left.HasValue && Right.HasValue; } }
        public string BatteryText
        {
            get
            {
                if(Split)return "左耳 "+Left+"%  ·  右耳 "+Right+"%";
                if(Online && Left.HasValue)return "左耳 "+Left+"%";
                if(Online && Right.HasValue)return "右耳 "+Right+"%";
                return Charge;
            }
        }
        public static string Icon(string name, string fallback)
        {
            if (Regex.IsMatch(name,@"mic(rophone)?\b|麦克风|话筒|领夹麦|麥克風",RegexOptions.IgnoreCase)) return "Mic";
            if (Regex.IsMatch(name,@"keyboard|键盘|鍵盤|Varmilo",RegexOptions.IgnoreCase)) return "Keyboard";
            return fallback;
        }
    }
    internal sealed class Snapshot
    {
        public static readonly object AudioGate=new object();
        public List<Headset> Headsets=new List<Headset>();
        public List<ExtraDevice> ExtrasFound=new List<ExtraDevice>();
        public MouseReading Mouse;
        public EarPower Power;
        public ulong Selected;
        public DateTime Measured=DateTime.MinValue;
        public DateTime MouseTime=DateTime.MinValue;
        public Headset Target { get { return Headsets.FirstOrDefault(x=>x.Address==Selected); } }

        public static Snapshot Scan(Snapshot old,ulong preferred,bool refresh)
        {
            var s=new Snapshot();
            s.Headsets=Devices.ListAudio();
            var target=s.Headsets.FirstOrDefault(x=>x.Address==preferred);
            if(preferred==0)
            {
                var last=s.Headsets.FirstOrDefault(x=>x.Address==old.Selected);
                target=(last!=null && last.Connected ? last : null) ?? s.Headsets.FirstOrDefault(x=>x.Connected) ?? last ?? s.Headsets.FirstOrDefault();
            }
            s.Selected=target!=null ? target.Address : preferred;
            try { s.ExtrasFound=Extras.Read(); } catch { }
            bool need=refresh || (DateTime.Now-old.Measured).TotalSeconds>=60 || DateTime.Now<old.Measured;
            bool readMouse=need || old.Mouse==null || (DateTime.Now-old.MouseTime).TotalSeconds>=(old.Mouse.Connected?20:8);
            s.Mouse=readMouse ? MousePower.Read() : old.Mouse;
            s.MouseTime=readMouse ? DateTime.Now : old.MouseTime;
            s.Measured=need ? DateTime.Now : old.Measured;
            if (target!=null && target.Connected)
            {
                if (need || old.Selected!=target.Address || old.Target==null || !old.Target.Connected)
                {
                    lock(AudioGate)
                    {
                        if(!Devices.ListAudio().Any(x=>x.Address==target.Address && x.Connected))
                        {
                            target.Connected=false;
                            return s;
                        }
                        s.Power=Devices.Read(target);
                    }
                }
                else s.Power=old.Power;
                s.MergeExtras(s.ExtrasFound);
            }
            return s;
        }

        public void MergeExtras(List<ExtraDevice> records)
        {
            ExtrasFound=records;
            if(Target==null || !Target.Connected || (Power!=null && Power.Source!="Windows"))return;
            var state=records.FirstOrDefault(x=>x.Address==Selected);
            if(state!=null)Power=state.Connected==true ? new EarPower { Level=state.Level, Source="Windows" } : null;
        }

        public List<Item> Items(string pin)
        {
            var result=new List<Item>();
            foreach(var h in Headsets)
            {
                var w=ExtrasFound.FirstOrDefault(x=>x.Address==h.Address && x.Connected==true);
                var ears=h.Connected && h.Address==Selected ? Power : null;
                int? pct=ears!=null ? ears.Display : w!=null ? w.Level : null;
                result.Add(new Item { Id=h.Address.ToString("X12"), Address=h.Address, Kind=Item.Icon(h.Name,"Ear"),
                    Left=ears==null ? null : ears.Left, Right=ears==null ? null : ears.Right,
                    Name=h.Name, Online=h.Connected, Level=h.Connected ? pct : null, Detail=h.Connected?"已连接此电脑":"未连接" });
            }
            if (Mouse!=null)
            {
                result.Add(new Item { Id="logitech", Kind="Mouse", Name=Mouse.Name, Online=Mouse.Connected,
                    Level=Mouse.Connected ? Mouse.Level : null, Detail=Mouse.Detail+(Mouse.Charging?" · 充电中":"") });
            }
            foreach(var e in ExtrasFound)
            {
                if(e.Address!=0 && Headsets.Any(h=>h.Address==e.Address)) continue;
                result.Add(new Item { Id=e.Id, Kind=e.IsMouse ? "Mouse" : Item.Icon(e.Name+" "+e.Category,"Bt"),
                    Name=e.Name, Online=e.Connected==true, Level=e.Connected==true ? e.Level : null,
                    Detail=e.Connected==true ? e.Detail : e.Connected==false ? "未连接" : "连接状态未知" });
            }
            return result.OrderByDescending(x=>x.Online).ThenByDescending(x=>x.Address!=0 && x.Address==Selected)
                .ThenByDescending(x=>x.Id==pin).ThenByDescending(x=>x.Level.HasValue).ToList();
        }
    }
}
