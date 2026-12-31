using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Linq;
namespace Orbit
{
    internal class TestView
    {
        [STAThread] static int Main(string[] args)
        {
            try
            {
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                Widget.Preview(app,args.Length==0 || args[0]!="fixture");
                return 0;
            } catch (Exception e) { Console.WriteLine(e);return 1; }
        }
    }
    internal partial class Widget
    {
        static void Save(Window w,string file)
        {
            var child=(FrameworkElement)w.Content;
            Reset(child);
            child.Measure(new Size(w.Width, double.IsNaN(w.Height) ? 2000 : w.Height));
            double h=double.IsNaN(w.Height) ? child.DesiredSize.Height : w.Height;
            child.Arrange(new Rect(0,0,w.Width,h));child.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(2*w.Width),(int)Math.Ceiling(2*h),192,192,PixelFormats.Pbgra32);
            bitmap.Render(child);
            var save=new PngBitmapEncoder();
            save.Frames.Add(BitmapFrame.Create(bitmap));
            using (var fs=File.Create(file+".png"))save.Save(fs);
        }
        static void Reset(DependencyObject el)
        {
            var view=el as UIElement;
            if(view!=null){view.InvalidateMeasure();view.InvalidateArrange();view.InvalidateVisual();}
            for(int idx=0;idx<VisualTreeHelper.GetChildrenCount(el);idx++)Reset(VisualTreeHelper.GetChild(el,idx));
        }
        static void CheckEarDisplay()
        {
            var w=new Widget { ready=true };
            w.InitWindows();w.ball.Left=800;w.ball.Top=200;
            var s=w.state;
            s.Headsets.Add(new Headset { Address=1,Name="HUAWEI FreeClip 2",Connected=true });
            s.Selected=1;
            s.Measured=DateTime.Now;
            double edge=w.ball.Left+w.ball.Width;
            Action<int?,int?,int?,string,string> examine=(l,r,total,expected,file)=>
            {
                s.Power=new EarPower { Left=l, Right=r, Case=88, Level=total };
                w.Paint();
                var one=s.Items("logitech").Single();
                var strip=w.El<Canvas>("Disc");
                var bubble=(Canvas)strip.Children[0];
                if(one.BatteryText!=expected || !bubble.ToolTip.ToString().Contains(expected) ||
                   one.Split!=(l.HasValue && r.HasValue) || strip.Children.Count!=1 || w.ball.Left+w.ball.Width!=edge)
                    throw new Exception(file+" incorrect battery binding, label or geometry");
                var paths=bubble.Children.OfType<System.Windows.Shapes.Path>().ToArray();
                if(one.Split)
                {
                    if(paths.Length!=4 || paths[0].Data.Bounds.Right>=32 || paths[2].Data.Bounds.Left<=32 ||
                       paths[1].Stroke!=w.B(Alert(l,"Mint")) || paths[3].Stroke!=w.B(Alert(r,"Mint")))
                        throw new Exception(file+" invalid side or warning color");
                    if(paths[1].Data.Bounds.Top>paths[3].Data.Bounds.Top && l>r)
                        throw new Exception("Larger reading should extend upward");
                }
                else if(paths.Length!=2 || paths[0].Data.Bounds.Width<54 || one.Level!=(l??r??total))
                    throw new Exception(file+" expected single full ring");
                Save(w.ball,file);
            };
            examine(84,37,37,"左耳 84%  ·  右耳 37%","dual");
            w.Panel();Save(w.detail,"dual-panel");
            w.page=All;w.Panel();Save(w.detail,"dual-list");
            examine(100,100,100,"左耳 100%  ·  右耳 100%","dual-full");
            examine(10,72,10,"左耳 10%  ·  右耳 72%","dual-left-low");
            examine(84,15,15,"左耳 84%  ·  右耳 15%","dual-right-low");
            examine(null,57,40,"右耳 57%","single-right");
            examine(71,null,40,"左耳 71%","single-left");
            examine(null,null,62,"62%","combined");
            examine(37,84,37,"左耳 37%  ·  右耳 84%","dual-reversed");
            for(int i=0;i<3;i++)
            {
                w.prefs.Size=i;w.ApplySize();
                Save(w.ball,"split-size"+i);
            }
            s.Target.Connected=false;
            var offline=s.Items("logitech").Single();
            if(offline.Split || offline.Left!=null || offline.Right!=null || offline.BatteryText!="—")
                throw new Exception("Offline ear readings retained");
            Console.WriteLine("Dual, per-ear colors, left-only, right-only, combined, offline and size checks OK");
        }
        static void CheckStartup(Widget w, string testPath)
        {
            // Never use the real Startup folder, even with the live device preview.
            string dir=Path.Combine(testPath,"登录 测试 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string target=Path.Combine(dir,"我的 电量球.exe");
            string shortcut=Path.Combine(dir,"OrbitBattery.lnk");
            var startup=new LoginStartup(dir,target);
            try
            {
                File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,target);
                w.login=startup;
                w.loginState=startup.Read();
                w.page=Settings;w.Panel();Save(w.detail,"settings-off");
                if(startup.Read()!=LoginState.Off || File.Exists(shortcut))throw new Exception("Unexpected auto-enable");
                var toggle=w.StartupSwitch();
                if(AutomationProperties.GetName(toggle)!="开机自启" || toggle.IsChecked!=false)
                    throw new Exception("Initial toggle state");
                Action<bool> change=value=>
                {
                    toggle.IsChecked=value;
                    toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    if(toggle.IsChecked!=value || w.loginError || File.Exists(shortcut)!=value ||
                       new LoginStartup(dir,target).Read()!=(value?LoginState.On:LoginState.Off))
                        throw new Exception("Login switch did not persist");
                };
                change(true);startup.Set(true);
                w.Panel();Save(w.detail,"settings");
                if(Directory.GetFiles(dir,"*.lnk").Length!=1)throw new Exception("Duplicate shortcut");
                var moved=new LoginStartup(dir,System.Reflection.Assembly.GetExecutingAssembly().Location);
                if(moved.Read()!=LoginState.OtherCopy)throw new Exception("Wrong target accepted");
                moved.Set(true);
                if(startup.Read()!=LoginState.OtherCopy)throw new Exception("Relocation failed");
                startup.Set(true);change(false);startup.Set(false);
                File.WriteAllText(shortcut,"unrelated");
                foreach(bool value in new[]{true,false})
                {
                    try {startup.Set(value);throw new Exception("Unrelated entry accepted");}
                    catch(IOException) {}
                    if(File.ReadAllText(shortcut)!="unrelated")throw new Exception("Other entry altered");
                }
                Console.WriteLine("Login shortcut and switch: on/off, repeat, Unicode, moved target and conflict OK");
            }
            finally
            {
                File.Delete(shortcut);
                File.Delete(target);
                Directory.Delete(dir);
            }
        }
        public static void Preview(Application app, bool live)
        {
            var testPath=Path.Combine(Environment.CurrentDirectory,"pref-test");
            var prefs=new Preferences(testPath){X=25.75,Y=-93,Size=2,Audio=1111,Pin="probe"};
            prefs.Save();
            var restored=new Preferences(testPath);restored.Load();
            if(restored.X!=25.75 || restored.Y!=-93 || restored.Size!=2 || restored.Audio!=1111 || restored.Pin!="probe")
                throw new Exception("Preference roundtrip failed");
            Console.WriteLine("Preferences OK");
            app.Resources=(ResourceDictionary)Resource("Theme.xaml");
            CheckEarDisplay();
            var view=new Widget();
            if(Alert(10,"Iris")!="Critical" || Alert(11,"Iris")!="Warm" || Alert(15,"Iris")!="Warm" ||
               Alert(16,"Iris")!="Iris" || Alert(0,"Iris")!="Critical" || Alert(null,"Iris")!="Iris")
               throw new Exception("Battery thresholds failed");
            Console.WriteLine("Alert colors OK");
            view.InitWindows();
            if(live)
            {
                view.state=Snapshot.Scan(new Snapshot(),0,true);
            }
            else
            {
                var data=view.state;
                data.Headsets.Add(new Headset { Address=1,Name="HUAWEI FreeClip 2", Connected=true });
                data.Headsets.Add(new Headset { Address=2,Name="Other", Connected=false });
                data.Selected=1;
                data.Power=new EarPower {Right=57,Case=74};
                data.Mouse=new MouseReading {Level=78,Connected=true,Detail="LIGHTSPEED"};
                data.Measured=DateTime.Now;
            }
            foreach(var item in view.state.Items("logitech"))
                Console.WriteLine("{0}: {1} {2} {3}",item.Name,item.Online,item.Charge,item.Kind);
            view.ready=true;
            view.ball.Left=800;view.ball.Top=200;
            var rightEdge=view.ball.Left+view.ball.Width;
            view.Paint();Save(view.ball,"online");
            if(view.ball.Left+view.ball.Width!=rightEdge)throw new Exception("Initial anchor moved");
            view.Panel();Save(view.detail,"panel");
            view.page=All;view.Panel();Save(view.detail,"all");
            CheckStartup(view,testPath);
            if(view.state.Target!=null)
            {
                view.state.Target.Connected=false;view.Paint();Save(view.ball,"offline");
                if(view.order.Contains(view.state.Target.Address.ToString("X12"))||view.ball.Left+view.ball.Width!=rightEdge)
                    throw new Exception("Disconnected ball still visible or moved the right anchor");
                view.page=Home;view.Panel();Save(view.detail,"reconnect");
                view.state.Target.Connected=true;
            }
            view.Paint();
            var orderBefore=view.order.ToArray();
            view.state.ExtrasFound.Add(new ExtraDevice { Name="Keyboard (test)",Id="dummy",Level=100, Connected=true });
            view.Paint();Save(view.ball,"three");
            if(!view.order.Take(orderBefore.Length).SequenceEqual(orderBefore)||view.order.Last()!="dummy"||view.ball.Left+view.ball.Width!=rightEdge)
                throw new Exception("Left insertion layout failed");
            view.state.ExtrasFound.Add(new ExtraDevice { Name="Microphone (test)",Id="dummy2",Level=12,Connected=true });
            view.Paint();Save(view.ball,"four");
            view.state.ExtrasFound.First(x=>x.Id=="dummy").Level=10;
            view.Paint();Save(view.ball,"warnings");
            if(view.order.Last()!="dummy2"||view.ball.Left+view.ball.Width!=rightEdge)throw new Exception("Left insertion failed");
            view.state.ExtrasFound.First(x=>x.Id=="dummy").Connected=false;view.Paint();
            if(view.order.Contains("dummy") || view.ball.Left+view.ball.Width!=rightEdge)throw new Exception("Layout collapse failed");
            Console.WriteLine("Right-side anchor, microphone and keyboard insertion and offline removal OK");
            view.state=new Snapshot();view.Paint();Save(view.ball,"empty");
        }
    }
}
