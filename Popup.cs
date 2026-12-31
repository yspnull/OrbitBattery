using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using Path=System.Windows.Shapes.Path;

namespace Orbit
{
    internal partial class Widget
    {
        static Thickness M(double l=0,double t=0,double r=0,double b=0) {return new Thickness(l,t,r,b);}
        TextBlock Text(string value,double size=13,string color="White",bool bold=false,bool numbers=false)
        {
            return new TextBlock { Text=value, FontSize=size, Foreground=B(color), FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center,
                FontFamily=new FontFamily(numbers?"Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI":"Microsoft YaHei UI") };
        }
        Viewbox Glyph(string key, string color, double size)
        {
            var canvas=new Canvas {Width=24,Height=24};
            canvas.Children.Add(new Path { Data=G(key),Stroke=B(color),StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round });
            return new Viewbox {Width=size,Height=size,Child=canvas,VerticalAlignment=VerticalAlignment.Center};
        }
        Border Tile(string key,string color)
        {
            return new Border {Width=36, Height=36, CornerRadius=new CornerRadius(12), Background=B(color=="Mint"?"Trend":color=="Muted"?"LightPanel":color=="Berry"?"Rose":color=="Orchid"?"LilacSoft":"Lilac"),
                Child=Glyph(key,color,20), Margin=M(0,0,11,0), VerticalAlignment=VerticalAlignment.Center};
        }
        Button ButtonOf(UIElement child,Action action,string name,string bg="Transparent",double height=34,bool stretch=false)
        {
            var b=new Button { Content=child, Height=height, Background=B(bg),
                HorizontalContentAlignment=stretch?HorizontalAlignment.Stretch:HorizontalAlignment.Center };
            AutomationProperties.SetName(b,name);
            b.Click+=(s,e)=>action();return b;
        }
        Button Small(string kind,string name,Action action)
        {
            var b=ButtonOf(Glyph(kind,"Muted",17),action,name);b.ToolTip=name;b.Width=32;return b;
        }
        StackPanel Line(params UIElement[] items)
        {
            var line=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            foreach(var item in items) line.Children.Add(item);
            return line;
        }
        DockPanel Row(FrameworkElement left,FrameworkElement mid,FrameworkElement right)
        {
            var row=new DockPanel {LastChildFill=true};
            if(left!=null){DockPanel.SetDock(left,Dock.Left);row.Children.Add(left);}
            if(right!=null){DockPanel.SetDock(right,Dock.Right);row.Children.Add(right);}
            if(mid!=null) row.Children.Add(mid);
            return row;
        }
        Border Bar(double width,int? value,string color)
        {
            var body=new Border { Height=4, Background=B("Rail"), CornerRadius=new CornerRadius(2), Width=width, HorizontalAlignment=HorizontalAlignment.Left };
            body.Child=new Border { HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(2),Background=B(Alert(value,color)),Width=width*(value??0)/100.0};
            return body;
        }
        Border Card(FrameworkElement content)
        {
            return new Border {Background=B("Panel"),CornerRadius=new CornerRadius(15), Padding=new Thickness(14), Child=content, Margin=M(0,0,0,9)};
        }
        StackPanel Titles(string title,string subtitle,string color)
        {
            var stack=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            stack.Children.Add(Text(title,13.5,"White",true));
            var line=Text(subtitle,11.5,color);line.Margin=M(0,3,0,0);
            stack.Children.Add(line);return stack;
        }
        UIElement Head()
        {
            var title=Text(page==Home?"设备电量":page==All?"全部设备":"悬浮球设置",16.5,"White",true);
            title.Margin=M(page==Home?4:0);
            var buttons=Line();
            if(page==Home || page==All)
            {
                var refresh=Small(manualScan?"Wait":"Refresh","刷新电量",()=>Refresh(true));
                refresh.IsEnabled=!manualScan && !switching;
                buttons.Children.Add(refresh);
            }
            if(page==Home)
            {
                var more=Small("Wait","悬浮球设置",()=>Open(Settings));
                buttons.Children.Add(more);
            }
            buttons.Children.Add(Small("Close","关闭面板",()=>detail.Hide()));
            var row=Row(page==Home ? null : Small("Back","返回",()=>Open(Home)),title,buttons);
            row.Margin=M(0,0,0,10);return row;
        }
        FrameworkElement Part(string name,int? level)
        {
            var stack=new StackPanel {Width=76};
            var nameLabel=Text(name,11.5,"Muted");
            var number=Text(level.HasValue?level.ToString()+"%":"—",15,Alert(level,level.HasValue?"White":"Muted"),true,true);
            stack.Children.Add(Row(null,nameLabel,number));
            var bar=Bar(76,level,"Mint");bar.Margin=M(0,7);
            stack.Children.Add(bar);return stack;
        }
        FrameworkElement AudioCard(Item current)
        {
            var stack=new StackPanel();
            bool live=current!=null && current.Online;
            bool choice=current!=null;
            string label=choice?current.Name:"选择蓝牙音频设备";
            string status=switching?CommandText():live?"已连接此电脑":choice?"未连接":"从配对设备中选择";
            if(live && !current.Level.HasValue && !switching)
                status+=manualScan?" · 正在读取":" · 未上报电量";
            var switcher=Row(Tile(choice?current.Kind:"Ear","Mint"),Titles(label,status,live?"Mint":"Muted"),Glyph("More","Muted",16));
            var pick=ButtonOf(switcher,()=>Open(All),"选择音频设备","Transparent",43,true);
            pick.IsEnabled=!switching;
            stack.Children.Add(pick);
            if(live && state.Power!=null)
            {
                var power=state.Power;
                var details=new StackPanel {Margin=M(0,13,0,2)};
                if(power.Left.HasValue || power.Right.HasValue)
                {
                    var one=Part("左耳",power.Left);
                    var two=Part("右耳",power.Right); two.Margin=M(13,0,13);
                    var three=Part("耳盒",power.Case);
                    details.Children.Add(Line(one,two,three));
                    details.ToolTip=current.Split ? "左半圈显示左耳，右半圈显示右耳" :
                        (power.Left.HasValue ? "整圈显示左耳电量" : "整圈显示右耳电量");
                }
                else if (current.Level.HasValue)
                {
                    details.Children.Add(Row(null,Text("电量",12,"Muted"),Text(current.Charge,16,"White",true,true)));
                    var bar=Bar(254,current.Level,"Mint");bar.Margin=M(0,6);details.Children.Add(bar);
                    if(power.Case.HasValue)
                    {
                        var box=Row(null,Text("耳盒",12,"Muted"),Text(power.Case+"%",14,Alert(power.Case,"White"),true,true));
                        box.Margin=M(0,8);details.Children.Add(box);
                    }
                }
                stack.Children.Add(details);
            }
            var actionIcon=Glyph(switching?"Wait":live?"Off":choice?"Link":"Bt","Ink",16);
            actionIcon.Margin=M(0,0,7);
            var go=ButtonOf(Line(actionIcon,Text(CommandText(),13,"Ink",true)),Switch,CommandText(),"Active",36);
            go.Margin=M(0,15,0,0);go.IsEnabled=!switching && ready;
            stack.Children.Add(go);
            return Card(stack);
        }
        FrameworkElement OtherCard(Item item)
        {
            var stack=new StackPanel();
            string info=item.Detail.StartsWith("Windows") ? "Windows 上报" : item.Detail;
            var top=Row(Tile(item.Kind,item.Color),Titles(item.Name,info,"Muted"),
                Text(item.Charge,18,Tint(item),true,true));
            var button=ButtonOf(top,()=>Open(All),item.Name+" · 查看全部设备","Transparent",41,true);
            stack.Children.Add(button);
            if(item.Level.HasValue)
            {
                var bar=Bar(254,item.Level,item.Color);bar.Margin=M(0,12,0,1);stack.Children.Add(bar);
            }
            return Card(stack);
        }
        FrameworkElement Entry(Item item)
        {
            bool active=item.Address==0 ? item.Id==prefs.Pin : item.Address==state.Selected;
            var tail=Line();
            bool showEars=item.Online && (item.Left.HasValue || item.Right.HasValue);
            if(item.Online && item.Level.HasValue && !showEars) tail.Children.Add(Text(item.Charge,13.5,Tint(item),true,true));
            if(active)
            {
                var tick=Glyph("Check",item.Color,15);tick.Margin=M(6);
                tail.Children.Add(tick);
            }
            var row=Row(Tile(item.Kind,item.Online?item.Color:"Muted"),
                Titles(item.Name,showEars ? item.BatteryText : item.Detail,"Muted"),tail);
            row.Margin=M(9,0,9,0);
            var pick=ButtonOf(row,()=>Choose(item),item.Name,active?"Panel":"Transparent",56,true);
            pick.IsEnabled=!switching && (item.Address!=0 || item.Online);
            return pick;
        }
        void AddCategory(StackPanel body,string title,IEnumerable<Item> entries)
        {
            if(!entries.Any())return;
            var subtitle=Text(title,11.5,"Muted");subtitle.Margin=M(5,6,0,7);
            body.Children.Add(subtitle);
            foreach(var item in entries)body.Children.Add(Entry(item));
        }
        FrameworkElement ListArea(StackPanel body)
        {
            var area=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Min(438,Math.Max(160,SystemParameters.WorkArea.Height-190)) };
            return area;
        }
        Button FooterButton(string caption, Action action)
        {
            var chevron=Glyph("More","Muted",13);chevron.Margin=M(4);
            var content=Line(Text(caption,12,"Muted"),chevron);content.Margin=M(7,0,3,0);
            return ButtonOf(content,action,caption,"Transparent",32);
        }
        void Overview(StackPanel host,List<Item> items)
        {
            var body=new StackPanel();
            var current=items.FirstOrDefault(x=>x.Address!=0 && x.Address==state.Selected);
            body.Children.Add(AudioCard(current));
            foreach(var item in items.Where(x=>x.Online && x!=current))body.Children.Add(OtherCard(item));
            if(note.Length>0)
            {
                var msg=Text(note,12,"White");msg.Margin=M(4,2,4,6);body.Children.Add(msg);
            }
            host.Children.Add(ListArea(body));
            var time=Text(manualScan?"正在读取…":state.Measured==DateTime.MinValue?"等待设备":"更新于 "+state.Measured.ToString("HH:mm"),11.5,"Muted");
            time.Margin=M(5);
            host.Children.Add(Row(null,time,FooterButton("全部设备",()=>Open(All))));
        }
        void DevicesPage(StackPanel host,List<Item> items)
        {
            var body=new StackPanel();
            AddCategory(body,"蓝牙音频  ·  选择要控制的设备",items.Where(x=>x.Address!=0));
            AddCategory(body,"其他设备  ·  点击移到最右侧",items.Where(x=>x.Address==0 && x.Online));
            AddCategory(body,"其他离线设备",items.Where(x=>x.Address==0 && !x.Online));
            if(items.Count==0)body.Children.Add(Text("暂未检测到设备",13,"Muted"));
            host.Children.Add(ListArea(body));
            var sys=FooterButton("打开蓝牙设置",BluetoothSettings);
            sys.HorizontalAlignment=HorizontalAlignment.Right;sys.Margin=M(0,7,0,0);host.Children.Add(sys);
        }
        void ShowStartupState(CheckBox toggle)
        {
            string hint="登录 Windows 后自动显示电量球";
            if(loginError)hint="设置失败，请检查启动文件夹权限";
            else if(loginState==LoginState.Conflict)hint="启动文件夹中已有同名快捷方式";
            else if(loginState==LoginState.Unavailable)hint="无法读取启动项，请重新打开设置";
            else if(loginState==LoginState.OtherCopy)hint="开启后将改用当前位置的电量球";
            bool enabled=loginState==LoginState.On;
            toggle.IsChecked=enabled;
            toggle.IsEnabled=loginState!=LoginState.Conflict && loginState!=LoginState.Unavailable;
            toggle.Content=Titles("开机自启",hint,loginError || !toggle.IsEnabled?"Warm":"Muted");
            toggle.ToolTip=hint;
            AutomationProperties.SetHelpText(toggle,hint);
        }
        CheckBox StartupSwitch()
        {
            var toggle=new CheckBox { Style=(Style)Application.Current.Resources["LoginSwitch"], Margin=M(0,10,0,0) };
            AutomationProperties.SetName(toggle,"开机自启");
            ShowStartupState(toggle);
            toggle.Click+=(s,e)=>
            {
                loginError=false;
                try { login.Set(toggle.IsChecked==true); }
                catch(Exception ex) { Debug.WriteLine(ex);loginError=true; }
                loginState=login.Read();
                ShowStartupState(toggle);
            };
            return toggle;
        }
        void SettingsPage(StackPanel host)
        {
            var body=new StackPanel();
            body.Children.Add(Text("显示大小",12,"Muted"));
            var sizes=Line();
            for(int i=0;i<3;i++)
            {
                int k=i;bool chosen=prefs.Size==k;string caption=new[]{"小","标准","大"}[i];
                var b=ButtonOf(Text(caption,12,chosen?"Ink":"White",chosen),()=>Size(k),caption,chosen?"Active":"LightPanel",32);
                b.Width=80;if(i>0)b.Margin=M(7);sizes.Children.Add(b);
            }
            sizes.Margin=M(0,10,0,0);body.Children.Add(sizes);
            body.Children.Add(new Border {Height=1,Background=B("Rail"),Margin=M(0,14,0,0)});
            body.Children.Add(StartupSwitch());
            host.Children.Add(Card(body));
            var desc=Text("拖动任一圆球可移动整排，位置自动保存。\n用链条按钮断开或重连所选音频设备。",12,"Muted");
            desc.LineHeight=21;desc.Margin=M(4,2,0,11);host.Children.Add(desc);
            var dev=FooterButton("全部设备",()=>Open(All));
            host.Children.Add(Row(null,ButtonOf(Text("蓝牙设置",12,"Muted"),BluetoothSettings,"蓝牙设置"),dev));
            var row=Line();
            var hide=ButtonOf(Text("隐藏到托盘",12),Hide,"隐藏到托盘","Panel",34);hide.Width=138;
            var exit=ButtonOf(Text("退出电量球",12),Quit,"退出电量球","Panel",34);exit.Width=138;exit.Margin=M(10);
            row.Children.Add(hide);row.Children.Add(exit);row.Margin=M(0,8,0,4);host.Children.Add(row);
        }
        void Panel()
        {
            var host=(StackPanel)detail.FindName("ContentHost");
            host.Children.Clear();host.Children.Add(Head());
            var items=state.Items(prefs.Pin);
            if(page==All) DevicesPage(host,items);
            else if(page==Settings) SettingsPage(host);
            else Overview(host,items);
        }
    }
}
