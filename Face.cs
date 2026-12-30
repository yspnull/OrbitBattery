using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Shapes;

namespace Orbit
{
    internal partial class Widget
    {
        const double Diameter=64,Step=74;
        double stripWidth=111;
        // Device order is stored from right to left. A new connection only appends.
        readonly List<string> order=new List<string>();
        Brush B(string key){ return (Brush)Application.Current.Resources[key]; }
        Geometry G(string key){ return (Geometry)Application.Current.Resources[key]; }
        static string Alert(int? level,string normal) {return level<=10?"Critical":level<=15?"Warm":normal;}
        string Tint(Item i) {return Alert(i.Level,i.Color);}
        static Point OnCircle(double angle)
        {
            double rad=angle*Math.PI/180.0;
            return new Point(32+27.6*Math.Cos(rad),32+27.6*Math.Sin(rad));
        }
        // On the split ring each side grows from six o'clock towards twelve.
        // Reserve space at both ends so even two full batteries stay distinguishable.
        static Geometry Ring(int value,int side=0)
        {
            if(value<=0)return null;
            if(side==0 && value==100)return new EllipseGeometry(new Point(32,32),27.6,27.6);
            double start=side==0 ? -90 : 90-side*9;
            double sweep=side==0 ? value*3.6 : -side*value*1.62;
            var g=new StreamGeometry();
            using(var ctx=g.Open())
            {
                ctx.BeginFigure(OnCircle(start),false,false);
                ctx.ArcTo(OnCircle(start+sweep),new Size(27.6,27.6),0,Math.Abs(sweep)>180,
                    sweep>0?SweepDirection.Clockwise:SweepDirection.Counterclockwise,true,false);
            }
            g.Freeze();return g;
        }
        static LinearGradientBrush Frost()
        {
            var brush=new LinearGradientBrush {StartPoint=new Point(.2,0),EndPoint=new Point(.72,1)};
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(249,255,255,255),0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(235,249,252,255),.44));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(228,232,242,248),1));
            brush.Freeze();
            return brush;
        }
        static readonly Brush Glass=Frost();
        static void At(Canvas c,FrameworkElement el,double x,double y)
        {
            Canvas.SetLeft(el,x); Canvas.SetTop(el,y); c.Children.Add(el);
        }
        void DrawLevel(Canvas body,int? value,string color,int side=0)
        {
            string rail=value<=10?"RedTrack":value<=15?"AmberTrack":"Rail";
            body.Children.Add(new Path {Data=Ring(100,side),Stroke=B(rail),StrokeThickness=3.6,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
            if(value.GetValueOrDefault()>0)
                body.Children.Add(new Path {Data=Ring(value.Value,side),Stroke=B(color),StrokeThickness=3.6,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
        }
        void DrawPair(Canvas body,Item item)
        {
            string left=Alert(item.Left,item.Color), right=Alert(item.Right,item.Color);
            DrawLevel(body,item.Left,left,-1);
            DrawLevel(body,item.Right,right,1);
            // Clip the same vector art into matching halves for independent warnings.
            var first=Glyph("Ear",left,32);
            first.Clip=new RectangleGeometry(new Rect(0,0,16,32));
            var second=Glyph("Ear",right,32);
            second.Clip=new RectangleGeometry(new Rect(16,0,16,32));
            At(body,first,16,16);
            At(body,second,16,16);
        }
        Canvas Bubble(Item item)
        {
            var body=new Canvas{Width=Diameter,Height=Diameter};
            var background=new Ellipse { Width=Diameter,Height=Diameter,Fill=Glass,
                Stroke=Brushes.White,StrokeThickness=1.1 };
            background.Effect=new System.Windows.Media.Effects.DropShadowEffect {
                Color=Color.FromRgb(39,64,82),ShadowDepth=2, BlurRadius=8, Opacity=.26 };
            body.Children.Add(background);
            if(item!=null && item.Split)DrawPair(body,item);
            else
            {
                string color=item==null ? "Muted" : Tint(item);
                DrawLevel(body,item==null?null:item.Level,color);
                At(body,Glyph(item==null ? (ready?"Bt":"Wait") : item.Kind,color,32),16,16);
            }
            string info=item==null ? (ready?"暂无已连接设备":"正在读取设备…") : item.Name+"   "+item.BatteryText;
            AutomationProperties.SetName(body,info);
            body.ToolTip=info+"\n单击查看详情  ·  右键设置";
            ToolTipService.SetInitialShowDelay(body,420);
            return body;
        }
        string CommandText()
        {
            if(switching)return switchingOn?"正在重连…":"正在断开…";
            if(state.Target==null)return "选择音频设备";
            return state.Target.Connected?"断开电脑连接":"尝试重连";
        }
        void Paint()
        {
            var online=state.Items(prefs.Pin).Where(x=>x.Online).ToList();
            order.RemoveAll(id=>!online.Any(x=>x.Id==id));
            foreach(var x in online) if(!order.Contains(x.Id))order.Add(x.Id);
            int n=Math.Max(1,order.Count);
            var strip=El<Canvas>("Disc");
            strip.Children.Clear();
            double width=111+Step*(n-1);
            if(width!=stripWidth)
            {
                double right=ball.Left+ball.Width;
                stripWidth=width;
                strip.Width=El<Canvas>("Pad").Width=width;
                ApplySize();
                if(!double.IsNaN(right))ball.Left=right-ball.Width;
                if(ball.IsVisible)ClampBall();
            }
            var target=state.Target;
            bool connected=target!=null && target.Connected;
            var b=El<Button>("Quick");
            Canvas.SetLeft(b,width-36);Canvas.SetTop(b,25);
            for(int idx=0;idx<n;idx++)
            {
                var item=online.Count==0?null:online.First(x=>x.Id==order[idx]);
                double left=9+(n-1-idx)*Step;
                At(strip,Bubble(item),left,9);
                if(item!=null && item.Address!=0 && item.Address==state.Selected)
                {
                    Canvas.SetLeft(b,left+49);Canvas.SetTop(b,57);
                }
            }
            b.IsEnabled=!switching && ready;
            b.Background=B(connected?"Active":"Lilac");
            El<Path>("ActionIcon").Data=G(switching || !ready ? "Wait" : target==null?"Bt":connected?"Off":"Link");
            El<Path>("ActionIcon").Stroke=B(connected?"Ink":"Iris");
            string tip=CommandText()+(target!=null ? " · "+target.Name : "");
            b.ToolTip=tip;
            AutomationProperties.SetName(b,tip);
            if(tray!=null)
            {
                string caption=string.Join("  ",online.Select(x=>x.Name+" "+x.BatteryText));
                if(caption.Length==0)caption="电量球";
                tray.Text=caption.Substring(0,Math.Min(63,caption.Length));
            }
            if(detail.IsVisible)Panel();
        }
    }
}
