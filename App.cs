using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Pt=System.Windows.Point;

namespace Orbit
{
    internal partial class Widget
    {
        Window ball,detail;
        Forms.NotifyIcon tray;
        System.Drawing.Icon icon;
        DispatcherTimer timer;
        IDisposable deviceEvents;
        int extraGeneration;
        bool extraReading,readAgain;
        Snapshot state=new Snapshot();
        Preferences prefs=new Preferences();
        LoginStartup login;
        LoginState loginState;
        bool loginError;
        int page, revision;
        bool scanning, manualScan, pending, switching, switchingOn, closing, moving, dragging, ready;
        DateTime nextClick=DateTime.MinValue;
        string note="";
        DateTime noteUntil;
        Pt origin,start;
        const int Home=0,All=1,Settings=2;

        [STAThread]
        public static void Main(string[] args)
        {
            bool created;
            using (var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\OrbitBattery_Show_v1",out created))
            {
                if(!created)
                {
                    // An automatic launch must not open a panel over a running instance.
                    if(!args.Contains(LoginStartup.Argument,StringComparer.OrdinalIgnoreCase))signal.Set();
                    return;
                }
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                app.Resources=(ResourceDictionary)Resource("Theme.xaml");
                var widget=new Widget();
                app.Startup+=(s,e)=>widget.Begin(signal);
                app.Run();
            }
        }
        static object Resource(string file)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
                return XamlReader.Load(stream);
        }
        T El<T>(string name) where T:FrameworkElement {return (T)ball.FindName(name);}
        void InitWindows()
        {
            ball=(Window)Resource("Ball.xaml");
            detail=(Window)Resource("Detail.xaml");
            ApplySize();
        }
        void Begin(EventWaitHandle signal)
        {
            prefs.Load();
            InitWindows();
            Application.Current.MainWindow=ball;
            var work=SystemParameters.WorkArea;
            ball.Left=(double.IsNaN(prefs.X) ? work.Right-8 : prefs.X)-ball.Width;
            ball.Top=double.IsNaN(prefs.Y) ? work.Bottom-ball.Height-84 : prefs.Y;
            int seconds=0;
            var disc=El<Canvas>("Disc");
            disc.MouseLeftButtonDown+=(s,e)=>
            {
                origin=CursorPt(); start=new Pt(ball.Left,ball.Top); moving=true; dragging=false;
                disc.CaptureMouse(); e.Handled=true;
            };
            disc.MouseMove+=(s,e)=>
            {
                if(!moving || e.LeftButton!=MouseButtonState.Pressed) return;
                var delta=CursorPt()-origin;
                if(!dragging && delta.Length<4) return;
                if(!dragging) detail.Hide();
                dragging=true; ball.Left=start.X+delta.X; ball.Top=start.Y+delta.Y;
            };
            disc.MouseLeftButtonUp+=(s,e)=>
            {
                if(!moving) return;
                moving=false;
                disc.ReleaseMouseCapture();
                if(dragging)
                {
                    ClampBall();
                    prefs.X=ball.Left+ball.Width; prefs.Y=ball.Top; prefs.Save();
                }
                else if(detail.IsVisible) detail.Hide(); else Open(Home);
                dragging=false; e.Handled=true;
            };
            disc.LostMouseCapture+=(s,e)=>moving=false;
            ball.MouseRightButtonUp+=(s,e)=> { if(detail.IsVisible && page==Settings) detail.Hide(); else Open(Settings); e.Handled=true; };
            El<Button>("Quick").Click+=(s,e)=>{if(detail.IsVisible)detail.Hide();Switch();};
            ball.Closing+=(s,e)=>{if(!closing) { e.Cancel=true; Quit(); }};
            ball.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape) detail.Hide();};
            detail.Closing+=(s,e)=>{if(!closing){e.Cancel=true;detail.Hide();}};
            detail.Deactivated+=(s,e)=>
            {
                if(!ball.IsMouseOver && !moving && !closing) detail.Hide();
            };
            detail.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){if(page==Home) detail.Hide(); else Open(Home);}};
            detail.SizeChanged+=(s,e)=>{if(detail.IsVisible) AlignDetail();};
            Forms.NotifyIcon ni=new Forms.NotifyIcon();
            icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            ni.Icon=icon; ni.Text="电量球"; ni.Visible=true;
            tray=ni;
            tray.MouseClick+=(s,e)=>ball.Dispatcher.BeginInvoke(new Action(()=>
            {
                if(closing) return;
                ShowBall();
                Open(e.Button==Forms.MouseButtons.Right ? Settings : Home);
            }));
            Application.Current.Exit+=(s,e)=>{ if(deviceEvents!=null)deviceEvents.Dispose(); ni.Visible=false; ni.Dispose(); icon.Dispose(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=(s,e)=>ball.Dispatcher.BeginInvoke(new Action(()=>{if(!closing) ClampBall();}));
            Paint();
            ball.Show(); ClampBall();
#if DEVICE_NOTICES
            var ui=ball.Dispatcher;
            try { deviceEvents=new WatchEvents(()=>ui.BeginInvoke(new Action(RefreshPeripherals))); }
            catch(Exception ex) { Debug.WriteLine(ex); }
#endif
            timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
            timer.Tick+=(s,e)=>
            {
                if(signal.WaitOne(0)){ShowBall();Open(Home);}
                if(note.Length>0 && DateTime.Now>=noteUntil) {note="";Paint();}
                if(++seconds>=4) { seconds=0; if(!switching) Refresh(false); }
                else if(seconds==2) RefreshPeripherals();
            };
            timer.Start();
            Refresh(true);
        }
        void ShowBall() { if(!ball.IsVisible) ball.Show(); ClampBall(); }
        void ApplySize()
        {
            ball.Width=stripWidth*prefs.Scale;ball.Height=94*prefs.Scale;
        }
        void Size(int index)
        {
            double right=ball.Left+ball.Width, cy=ball.Top+ball.Height/2;
            prefs.Size=index; ApplySize();
            ball.Left=right-ball.Width;ball.Top=cy-ball.Height/2;ClampBall();
            prefs.X=ball.Left+ball.Width;prefs.Y=ball.Top;prefs.Save();Panel();
        }
        Pt CursorPt()
        {
            var pos=Forms.Control.MousePosition;
            return PresentationSource.FromVisual(ball).CompositionTarget.TransformFromDevice.Transform(new Pt(pos.X,pos.Y));
        }
        Rect WorkArea()
        {
            var source=PresentationSource.FromVisual(ball);
            if(source==null) return SystemParameters.WorkArea;
            var ct=source.CompositionTarget;
            var center=ct.TransformToDevice.Transform(new Pt(ball.Left+ball.Width*.5,ball.Top+ball.Height*.5));
            var area=Forms.Screen.FromPoint(new System.Drawing.Point((int)center.X,(int)center.Y)).WorkingArea;
            return new Rect(ct.TransformFromDevice.Transform(new Pt(area.Left,area.Top)),ct.TransformFromDevice.Transform(new Pt(area.Right,area.Bottom)));
        }
        static double Confine(double v,double min,double max) {return Math.Max(min,Math.Min(max,v));}
        void ClampBall()
        {
            var area=WorkArea();
            ball.Left=Confine(ball.Left,area.Left-5,area.Right-ball.Width+5);
            ball.Top=Confine(ball.Top,area.Top-5,area.Bottom-ball.Height+5);
            if(detail.IsVisible) AlignDetail();
        }
        void AlignDetail()
        {
            var area=WorkArea();
            double next=ball.Left+ball.Width-6;
            if(next+detail.Width>area.Right) next=ball.Left-detail.Width+6;
            detail.Left=Confine(next,area.Left,area.Right-detail.Width);
            detail.Top=Confine(ball.Top+(ball.Height-detail.ActualHeight)*.5,area.Top,area.Bottom-detail.ActualHeight);
        }
        void Open(int where)
        {
            if(where==Settings)
            {
                if(login==null)login=LoginStartup.CurrentUser();
                loginState=login.Read();
                loginError=false;
            }
            page=where; Panel();
            detail.UpdateLayout();
            AlignDetail();
            if(!detail.IsVisible) detail.Show();
            detail.Activate();AlignDetail();
            if(where==All && !switching) Refresh(false);
        }
        void Hide()
        {
            detail.Hide();ball.Hide();
        }
        void Quit()
        {
            if(closing) return;
            closing=true;
            if(timer!=null)timer.Stop();
            Application.Current.Dispatcher.BeginInvoke(new Action(()=>Application.Current.Shutdown()));
        }
        void BluetoothSettings()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth"){UseShellExecute=true}); detail.Hide(); }
            catch { Message("请在 Windows 设置里打开蓝牙"); }
        }
        void Message(string value)
        {
            note=value;noteUntil=DateTime.Now.AddSeconds(6);Paint();
        }
        void Choose(Item item)
        {
            if(switching)return;
            revision++;
            if(item.Address!=0) prefs.Audio=item.Address;
            else
            {
                prefs.Pin=item.Id;
                order.Remove(item.Id);
                order.Insert(0,item.Id);
            }
            prefs.Save(); note="";
            if(item.Address!=0)
            {
                state.Selected=item.Address; state.Power=null;
            }
            page=Home;Paint();Refresh(true);
        }
        string Signature(Snapshot value)
        {
            var p=value.Power;
            return string.Join("|",value.Items(prefs.Pin).Select(x=>x.Id+x.Name+x.Detail+x.Online+x.Level))+
                (p==null?"":p.Left+"-"+p.Right+"-"+p.Case)+value.Measured.Ticks+"."+value.Selected;
        }
        // Coalesce bursts of device events. The peripheral list should not wait on a
        // sleeping mouse or a Bluetooth audio operation, and older scans must not undo it.
        async void RefreshPeripherals()
        {
            if(closing || !ready)return;
            if(extraReading) { readAgain=true; return; }
            extraReading=true;
            try
            {
                await Task.Delay(100);
                if(closing)return;
                readAgain=false;
                var records=await Task.Run(()=>Extras.Read());
                if(closing)return;
                string previous=Signature(state);
                state.MergeExtras(records);
                extraGeneration++;
                if(Signature(state)!=previous)Paint();
            }
            catch(Exception ex) { Debug.WriteLine(ex); }
            finally
            {
                extraReading=false;
                if(readAgain && !closing) {readAgain=false;RefreshPeripherals();}
            }
        }
        async void Refresh(bool full)
        {
            if(closing || switching) return;
            if(scanning) {pending|=full;return;}
            int v=revision, seenExtras=extraGeneration;
            scanning=true;manualScan=full;
            if(full && detail.IsVisible) Panel();
            var current=state; ulong preferred=prefs.Audio;
            try
            {
                var updated=await Task.Run(()=>Snapshot.Scan(current,preferred,full));
                if(closing || switching || v!=revision)return;
                if(extraGeneration!=seenExtras)updated.MergeExtras(state.ExtrasFound);
                bool changed=!ready || full || Signature(updated)!=Signature(state);
                state=updated;ready=true;manualScan=false;
                if(changed)Paint();
            }
            catch(Exception ex)
            {
                Debug.WriteLine(ex);
                if(!closing && full)Message("读取遇到问题，请稍后再试");
            }
            finally
            {
                scanning=false;manualScan=false;
                if(!closing && full && detail.IsVisible) Panel();
                if(pending && !switching && !closing) { pending=false;Refresh(true); }
            }
        }
        async void Switch()
        {
            if(closing || switching || DateTime.Now<nextClick) return;
            var target=state.Target;
            if(target==null) {Open(All);return;}
            ulong address=target.Address;
            bool connect=!target.Connected;
            revision++;
            switching=true;switchingOn=connect;note="";Paint();
            bool good=false;
            try
            {
                good=await Task.Run(()=>{lock(Snapshot.AudioGate) return Control.Request(address,connect);});
                if(closing) return;
                var latest=await Task.Run(()=>Devices.ListAudio());
                state.Headsets=latest;
                state.Power=null;
                good=state.Target!=null && state.Target.Connected==connect;
            }
            catch (Exception ex) {Debug.WriteLine(ex);}
            finally
            {
                switching=false;
                nextClick=DateTime.Now.AddMilliseconds(800);
                if(!closing)
                {
                    if(good) Message(connect?"已重新连接此电脑":"已与此电脑断开");
                    else { Message(connect?"重连未成功，请检查耳机后重试":"仍在连接，请稍后重试");Open(Home); }
                    Refresh(true);
                }
            }
        }
    }
}
