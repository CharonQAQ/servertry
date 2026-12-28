using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Windows.Forms.Integration;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Controls.Primitives;

// Keep the settings window on the work area of its own monitor. WPF lays
// out in DIPs, while the per-monitor-aware window bounds are in pixels.
internal sealed class SettingsLayout
{
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    readonly Window view;
    readonly DispatcherTimer settled=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
    readonly ScaleTransform fit=new ScaleTransform();
    HwndSource source;
    bool queued,closed;
    bool? compact;
    internal SettingsLayout(Window window){
        view=window;
        Item<Grid>("LayoutRoot").LayoutTransform=fit;
        view.SourceInitialized+=delegate{
            source=(HwndSource)PresentationSource.FromVisual(view);
            source.AddHook(Hook);
            Refresh();
        };
        settled.Tick+=delegate{settled.Stop();Queue();};
        view.SizeChanged+=delegate{Queue();};
        view.Closed+=delegate{
            closed=true;
            settled.Stop();
            if(source!=null && !source.IsDisposed)source.RemoveHook(Hook);
        };
    }
    T Item<T>(string name) where T:FrameworkElement{return (T)view.FindName(name);}
    IntPtr Hook(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
        // Let WPF process the DPI change before reading the device transform.
        if(msg==0x02e0 || msg==0x007e || msg==0x001a || msg==0x0232)Refresh();
        return IntPtr.Zero;
    }
    internal void Refresh(){
        if(closed)return;
        Queue();settled.Stop();settled.Start();
    }
    void Queue(){
        if(closed || queued)return;
        queued=true;
        view.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,(Action)delegate{
            queued=false;
            if(closed || !view.IsVisible || view.WindowState!=WindowState.Normal ||
                source==null || source.IsDisposed || source.CompositionTarget==null)return;
            var area=System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
            var device=source.CompositionTarget.TransformToDevice;
            if(area.Width<100 || area.Height<100 || device.M11<=0 || device.M22<=0)return;
            Arrange(area.Width/device.M11,area.Height/device.M22);
            view.UpdateLayout();
            Bounds b;
            if(closed || source.IsDisposed || !GetWindowRect(source.Handle,out b))return;
            int x=KeepVisible(b.Left,b.Right-b.Left,area.Left,area.Right);
            int y=KeepVisible(b.Top,b.Bottom-b.Top,area.Top,area.Bottom);
            if(x!=b.Left || y!=b.Top)
                SetWindowPos(source.Handle,IntPtr.Zero,x,y,0,0,0x0015); // no resize, z-order or activation
        });
    }
    internal static int KeepVisible(int pos,int size,int min,int max){
        return Math.Max(min,Math.Min(pos,max-size));
    }
    internal void Arrange(double width,double height){
        double cap=Math.Min(470,Math.Floor(width)-16);
        view.MaxHeight=Math.Max(1,Math.Floor(height)-16);
        view.Width=Math.Max(1,cap);
        // Use normal-size text and reflow first. Only exceptionally narrow
        // desktops need further reduction to keep the longest controls usable.
        double scale=Math.Max(0.1,Math.Min(1,(cap-12)/344));
        fit.ScaleX=fit.ScaleY=scale;
        bool narrow=cap<470;
        Item<Grid>("Header").Height=44;
        if(compact==narrow)return;
        compact=narrow;
        Item<StackPanel>("Cards").Margin=narrow?new Thickness(9,9,9,10):new Thickness(17,10,17,14);
        Item<UniformGrid>("Presets").Columns=narrow?4:7;
        Item<UniformGrid>("TimeInputs").Columns=narrow?1:2;
        foreach(var name in new[]{"Rules","RemoteBadge","ManualActions","Reconnect","ServerTime"}){
            var control=Item<FrameworkElement>(name);
            var row=(Grid)control.Parent;
            if(row.RowDefinitions.Count==0){
                row.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                row.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            }
            Grid.SetRow(control,narrow?1:0);
            control.Margin=narrow?new Thickness(0,7,0,0):new Thickness(0);
            control.HorizontalAlignment=narrow?HorizontalAlignment.Left:HorizontalAlignment.Right;
        }
    }
}

internal sealed partial class OptionsForm
{
    internal readonly Window View;
    readonly SettingsLayout layout;
    internal int Seconds;
    internal bool Saved;
    internal bool WatchBlack { get {return Box("WatchBlack").IsChecked==true;} }
    internal bool ControlBlack { get {return Box("ControlBlack").IsChecked==true;} }
    internal bool Watching { get; private set; }
    internal Action<int> OnTest;
    internal Action<DisplayPlan,bool,bool,bool> OnRoute;
    internal Action OnExitRoute;
    internal Action OnRearm;
    internal Action PageChanged;
    bool tryingRoute;
    string testedKey, inspectedKey;
    internal bool Inspecting {get{return Find<FrameworkElement>("RoutePanel").Visibility==Visibility.Visible;}}
    bool testing;
    string result="";
    readonly Dictionary<int,Button> presets = new Dictionary<int,Button>();
    static Brush Tint(string hex){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;}
    static readonly Brush blue=Tint("#087664"), muted=Tint("#395E56"), soft=Tint("#E9F1EF"), mint=Tint("#79E6D5"), gold=Tint("#FFDA8B");
    internal T Find<T>(string name) where T:FrameworkElement {return (T)View.FindName(name);}
    Button Btn(string name){return Find<Button>(name);}
    TextBox Input(string name){return Find<TextBox>(name);}
    TextBlock Txt(string name){return Find<TextBlock>(name);}
    CheckBox Box(string name){return Find<CheckBox>(name);}
    internal OptionsForm(int duration,bool startup,bool watchBlack,bool controlBlack,bool watching,System.Drawing.Icon icon)
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"))
            View=(Window)XamlReader.Load(stream);
        layout=new SettingsLayout(View);
        layout.Arrange(SystemParameters.WorkArea.Width,SystemParameters.WorkArea.Height);
        View.Icon=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        ElementHost.EnableModelessKeyboardInterop(View);
        Box("Automatic").IsChecked=duration>0;
        Box("Login").IsChecked=startup;
        Box("WatchBlack").IsChecked=watchBlack;
        Box("ControlBlack").IsChecked=controlBlack;
        Btn("UseWatch").Click+=delegate{SelectMode(true);};
        Btn("UseControl").Click+=delegate{SelectMode(false);};
        SelectMode(watching);
        foreach(int v in new int[]{1,3,5,10,15,30,60}){
            int n=v;
            var b=new Button{Content=n+" 分",Margin=new Thickness(3,0,3,0),Padding=new Thickness(0),FontSize=12,Height=30};
            presets.Add(n,b);
            Find<System.Windows.Controls.Primitives.UniformGrid>("Presets").Children.Add(b);
            b.Click+=delegate{ SetTime(n*60); };
        }
        SetTime(Math.Abs(duration));
        int server=Preferences.ServerMinutes();
        Input("ServerMinutes").Text=Math.Abs(server).ToString();
        Box("ServerAuto").IsChecked=server>0 && RoutePolicy.Approved()!="";
        foreach(string k in new string[]{"Minutes","Seconds","ServerMinutes"}){
            var input=Input(k);
            input.TextChanged+=delegate{ result=""; Validate(); };
            input.GotKeyboardFocus+=delegate{input.Dispatcher.BeginInvoke((Action)input.SelectAll,DispatcherPriority.Input);};
            input.PreviewTextInput+=(s,e)=>{foreach(char c in e.Text)if(c<'0'||c>'9') e.Handled=true;};
        }
        foreach(string k in new string[]{"MinLess","MinMore","SecLess","SecMore"}){
            int delta=(k.StartsWith("Min")?60:1)*(k.EndsWith("More")?1:-1);
            Btn(k).Click+=delegate{SetTime(Math.Max(1,Math.Min(86400,ReadTime()+delta)));};
        }
        Btn("ServerLess").Click+=delegate{Input("ServerMinutes").Text=Math.Max(1,ReadServer()-1).ToString();};
        Btn("ServerMore").Click+=delegate{Input("ServerMinutes").Text=Math.Min(1440,ReadServer()+1).ToString();};
        Btn("Save").Click+=delegate{
            int total=ReadTime();
            if(total<=0 || ReadServer()==0 || testing || tryingRoute)return;
            Seconds=Box("Automatic").IsChecked==true?total:-total;
            try{
                var light=ReadLights();
                if(light==null)return;
                int minutes=ReadServer();
                Preferences.Save(Seconds,Box("Login").IsChecked==true,WatchBlack,ControlBlack,
                    Box("ServerAuto").IsChecked==true && RoutePolicy.Approved()!="" ? minutes : -minutes);
                light.Save();
                Saved=true;
                View.Close();
            }catch(Exception ex){MessageBox.Show(View,ex.Message,"保存失败");}
        };
        Btn("Cancel").Click+=delegate{View.Close();};
        Btn("Test").Click+=delegate{
            int total=ReadTime();
            if(OnTest!=null && (testing||total>0))OnTest(testing?0:total);
        };
        Txt("History").Text=Preferences.LastAuto();
        CheckResult(RoutePolicy.LastCheck());
        Btn("Inspect").Click+=delegate{ShowPage(true);};
        Btn("PhysicalTab").Click+=delegate{ShowPage(false);};
        Btn("Scan").Click+=delegate{ScanRoute(null);};
        Btn("Separate").Click+=delegate{
            if(tryingRoute || testing)return;
            var api=new DisplayApi();
            try{
                var before=api.Query(false);
                NormalDisplay.Check(api,before);
                if(MessageBox.Show(View,"只保留内屏输出，并将这个布局保存为 Windows 的日常显示设置。独立虚拟屏驱动保留，画面可能短暂闪烁。继续吗？",
                    "解除虚拟屏复制",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                testedKey=null;
                NormalDisplay.Separate(api,before,true);
                ScanRoute("已解除复制。接管前请核对当前布局的验证状态。");
                if(PageChanged!=null)PageChanged();
            }catch(Exception e){ScanRoute(null);MessageBox.Show(View,e.Message,"装死 · 显示设置");}
        };
        Btn("Trial").Click+=delegate{
            if(tryingRoute || testing || OnRoute==null)return;
            var p=DisplayPlan.Inspect(new DisplayApi());
            if(!p.Ready || inspectedKey!=p.Key){ScanRoute("配置有变化，请重新检查。");return;}
            if(MessageBox.Show(View,"请确认你在电脑旁，且已断开远程连接。试切会让实体屏短暂失去画面，窗口可能重新排列。10 秒后程序尝试恢复，键鼠操作可提前结束。继续吗？",
                "本机虚拟屏试切",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            testedKey=null;
            RouteBusy(true);
            try{OnRoute(p,true,false,false);}catch(Exception e){TrialEnded(null,e.Message);}
        };
        Btn("EnableRoute").Click+=delegate{
            var p=DisplayPlan.Inspect(new DisplayApi());
            if(!p.Ready || testedKey!=p.Key){testedKey=null;ScanRoute("需要在当前布局下重新试切。");return;}
            ChangeRoute(testedKey);
        };
        Btn("DisableRoute").Click+=delegate{
            if(MessageBox.Show(View,"将立即停用自动接管并清除验证，重新启用需再次试切。继续吗？",
                "停用主机模式",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)ChangeRoute("");
        };
        Btn("StartRoute").Click+=delegate{BeginRoute(false);};
        Btn("Reconnect").Click+=delegate{BeginRoute(true,true);};
        Btn("Legacy").Click+=delegate{BeginRoute(true);};
        Btn("ExitRoute").Click+=delegate{if(OnExitRoute!=null)OnExitRoute();};
        InitDashboard();
        Validate();
    }
    internal void CheckResult(string status){
        Txt("CheckResult").Text=status;
        Txt("CheckResult").Visibility=String.IsNullOrEmpty(status)?Visibility.Collapsed:Visibility.Visible;
    }
    void BeginRoute(bool reconnect,bool direct=false){
            if(tryingRoute || testing || OnRoute==null)return;
            var plan=DisplayPlan.Inspect(new DisplayApi());
            if(!plan.Ready || plan.Key!=inspectedKey || plan.Key!=RoutePolicy.Approved()){ScanRoute(null);return;}
            string prompt="请先断开远程并关闭远程软件的防窥、关屏功能。UU 请选「不关闭」。先在本机开始，等内屏熄灭后再连接。\n\n"+
                (direct?"在远端点击绿色按钮，然后断开。点击后 15 秒恢复，最长 90 秒。只有独立虚拟屏单独输出时才显示按钮。":
                 reconnect?"检测到 UU 显示信号消失 15 秒后尝试恢复。关闭防窥时可能检测不到，最长 10 分钟。":
                 "正式接管不限时。键鼠输入和关闭设置不会退出。请确认已保存工作，远程操作期间实体屏仍有可能亮起。")+
                "\n\n按 Ctrl + Alt + Shift + F10 可退出。若 UU 占用显示，将等它释放。系统卡死时无法保证恢复。现在开始吗？";
            if(MessageBox.Show(View,prompt,direct?"虚拟屏直连测试":reconnect?"10 分钟回连检查":"立即接管",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var fresh=DisplayPlan.Inspect(new DisplayApi());
            if(!fresh.Ready || fresh.Key!=plan.Key || fresh.Key!=RoutePolicy.Approved() ||
                (direct && !fresh.Original.PanelOnly) || !plan.Original.Restored(fresh.Original)){
                ScanRoute("显示配置已改变，本次测试未启动。请重新检查。");return;
            }
            RouteBusy(true);
            Txt("RouteState").Text="正在启动主机模式";
            Find<ScrollViewer>("PageScroll").ScrollToTop();
            try{OnRoute(fresh,false,reconnect,direct);}catch(Exception e){TrialEnded(null,e.Message);}

    }
    internal void ShowPage(bool server){
        if(tryingRoute || testing)return;
        if(!openingLive && server && ReadTime()==0){Input("Minutes").Focus();return;}
        if(!server && ReadServer()==0){Input("ServerMinutes").Focus();return;}
        Navigate(false,true);
        Find<FrameworkElement>("RoutePanel").Visibility=server?Visibility.Visible:Visibility.Collapsed;
        Find<FrameworkElement>("PhysicalPanel").Visibility=server?Visibility.Collapsed:Visibility.Visible;
        Btn("Inspect").Background=server?Brushes.White:Brushes.Transparent;
        Btn("PhysicalTab").Background=server?Brushes.Transparent:Brushes.White;
        Btn("Inspect").Foreground=server?blue:muted;
        Btn("PhysicalTab").Foreground=server?muted:blue;
        Txt("Hint").Text=server?"Ctrl + Alt + Shift + F10 退出接管":"按 Esc 或双击左键恢复画面";
        Find<ScrollViewer>("PageScroll").ScrollToTop();
        if(server)ScanRoute(null);else RouteLabel();
        if(PageChanged!=null && !openingLive)PageChanged();
    }
    int ReadServer(){
        int n;
        return Int32.TryParse(Input("ServerMinutes").Text,NumberStyles.None,CultureInfo.InvariantCulture,out n)
            && n>=1 && n<=1440?n:0;
    }
    void ChangeRoute(string key){
        try{
            RoutePolicy.Set(key);
            testedKey=null;
            Box("ServerAuto").IsChecked=false;
            if(OnRearm!=null)OnRearm();
            ScanRoute(key==""?"已停用主机模式。":"验证已保存。现在可以手动接管，自动接管需另行开启。");
        }catch(Exception e){MessageBox.Show(View,e.Message,"保存失败");}
    }
    internal void RouteLabel(){
        var enabled=RoutePolicy.Approved()!="";
        bool auto=enabled && Preferences.ServerMinutes()>0;
        Txt("RouteLabel").Text=Inspecting?
            (enabled?"已验证 · "+(auto?"自动接管已开启":"可手动接管"):"尚未验证 · 需独立虚拟屏驱动（VDD）"):
            (auto?"已开启自动接管 · 下方空闲设置用于 UU 防窥期间":"全屏纯黑 · 保持当前显示布局");
        Box("ServerAuto").IsEnabled=enabled;
        Btn("DisableRoute").Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    internal void ScanRoute(string message){
        RouteLabel();
        Find<Border>("StatusCard").Background=Tint("#EDF6F3");
        Txt("RouteState").Foreground=Tint("#183B37");
        var plan=DisplayPlan.Inspect(new DisplayApi());
        inspectedKey=plan.Key;
        if(!plan.Ready || testedKey!=plan.Key)testedKey=null;
        Txt("Routes").Text=plan.Summary??"无法确认当前显示设备";
        Txt("RouteState").Text=!plan.Ready?"暂不可切换":testedKey!=null?"试切已结束，请核对原屏幕": "显示路径预检通过";
        bool valid=plan.Ready && plan.Key==RoutePolicy.Approved();
        bool clone=plan.Original!=null && plan.Original.PanelClone;
        Btn("Separate").Visibility=clone?Visibility.Visible:Visibility.Collapsed;
        Btn("Separate").IsEnabled=clone && !tryingRoute && !new DisplayApi().Blocked();
        Btn("Trial").Visibility=clone?Visibility.Collapsed:Visibility.Visible;
        if(plan.Ready && !valid)Txt("RouteLabel").Text="当前布局尚未验证 · 请先在本机试切";
        if(clone)Txt("RouteLabel").Text="当前正在复制显示 · 可将虚拟屏切换为待命";
        if(plan.Ready && plan.Original.PanelOnly && testedKey==null)
            Txt("RouteState").Text="普通模式 · 仅内屏输出";
        Txt("Reason").Text=plan.Reason??message??(valid?"正式接管不限时。按 Ctrl + Alt + Shift + F10 恢复显示。":"请在本机完成 10 秒试切。");
        Btn("Legacy").IsEnabled=Btn("StartRoute").IsEnabled=valid && !tryingRoute;
        Btn("Reconnect").IsEnabled=valid && plan.Original.PanelOnly && !tryingRoute;
        if(!valid && Box("ServerAuto").IsChecked!=true)Box("ServerAuto").IsEnabled=false;
        Btn("Trial").IsEnabled=plan.Ready && !tryingRoute;
        Btn("EnableRoute").Visibility=testedKey!=null?Visibility.Visible:Visibility.Collapsed;
    }
    bool openingLive;
    internal void LiveRoute(RouteSession session,bool remote){
        if(!tryingRoute){
            openingLive=true;
            try{ShowPage(true);}finally{openingLive=false;}
            RouteBusy(true);
        }
        Btn("Cancel").Content="关闭";
        var state=session.Output;
        Txt("RouteLabel").Text=(session.Direct?"直连测试":session.Reconnect?"回连检查":"正式接管 · 不限时")+"   ·   "+session.ElapsedText;
        Txt("RouteState").Text=session.Cancelled?"正在退出，核对原布局":state.Title;
        Txt("Routes").Text=state.Detail;
        var card=Find<Border>("StatusCard");
        card.Background=state.Warning?warm:state.Kind=="solo"?good:soft;
        Txt("RouteState").Foreground=state.Warning?warning:state.Kind=="solo"?green:muted;
        Txt("Reason").Text=state.Warning?state.Advice:session.Direct?
            (session.Confirmed?"已收到点击。请断开远程，等待恢复。":"请从远端点击绿色按钮。"):
            "关闭此窗口不会退出。可用下方按钮、快捷键或托盘恢复显示。";
        Btn("ExitRoute").IsEnabled=!session.Cancelled;
        Btn("ExitRoute").Visibility=Visibility.Visible;
        Btn("ExitRoute").Content=session.Reconnect?"结束测试":"退出接管";
        Btn("Save").Visibility=Visibility.Collapsed;
        if(session.Direct)CheckResult((session.Confirmed?"已收到点击":"等待远端确认")+" · 最多剩余 "+session.Remaining+" 秒");
        else if(session.Reconnect)CheckResult(session.DisconnectSeconds>0?"信号已消失，"+session.DisconnectSeconds+" 秒后结束测试":
            remote || session.UuOwns?"已检测到 UU 显示信号。":"尚未检测到 UU 显示信号。");
    }
    static readonly Brush warm=Tint("#FFF3E0"),good=Tint("#E4F7F1"),warning=Tint("#91440E"),green=Tint("#12654F");
    void RouteBusy(bool busy){
        tryingRoute=busy;
        Find<FrameworkElement>("RoutePanel").IsEnabled=!busy;
        foreach(string id in new[]{"Home","LightTab","Inspect","PhysicalTab","Scan","Trial","Test","Save","DisableRoute","EnableRoute","StartRoute","Reconnect","Legacy"})
            Btn(id).IsEnabled=!busy;
        if(busy)Txt("RouteState").Text="试切中 · 10 秒后尝试恢复";
        else {
            Btn("Cancel").Content="取消";
            Btn("ExitRoute").Visibility=Visibility.Collapsed;
            Btn("Save").Visibility=Visibility.Visible;
            Validate();
        }
    }
    internal void TrialEnded(string key,string message){
        testedKey=key;
        RouteBusy(false);
        ScanRoute(message);
    }
    void SetTime(int t){
        Input("Minutes").Text=(t/60).ToString();
        Input("Seconds").Text=(t%60).ToString("00");
    }
    int ReadTime(){
        int m,s;
        if(!Int32.TryParse(Input("Minutes").Text,NumberStyles.None,CultureInfo.InvariantCulture,out m)||
           !Int32.TryParse(Input("Seconds").Text,NumberStyles.None,CultureInfo.InvariantCulture,out s)||
           m>1440||s>59||m*60+s>86400)return 0;
        return m*60+s;
    }
    void Validate(){
        int total=ReadTime();
        foreach(var p in presets){
            bool on=p.Key*60==total;
            p.Value.Foreground=on?Brushes.White:muted;
            p.Value.Background=on?blue:soft;
        }
        Btn("Save").IsEnabled=total>0&&ReadServer()>0&&!testing&&!tryingRoute;
        Txt("ServerError").Visibility=ReadServer()==0?Visibility.Visible:Visibility.Collapsed;
        Btn("Test").IsEnabled=total>0&&!tryingRoute;
        Txt("Error").Visibility=total==0?Visibility.Visible:Visibility.Collapsed;
        if(!testing)Txt("TestText").Text=result!=""?result:
           "按上方时长等待键鼠空闲，临时忽略 UU。黑屏 5 秒后自动恢复。";
    }
    internal void SelectMode(bool watch){
        Watching=watch;
        Btn("UseWatch").Background=watch?blue:soft;
        Btn("UseWatch").Foreground=watch?Brushes.White:muted;
        Btn("UseControl").Background=watch?soft:blue;
        Btn("UseControl").Foreground=watch?muted:Brushes.White;
    }
    internal void Display(string state, bool detected, bool bypass, bool usingWatch){
        Txt("Status").Text=state;
        Find<System.Windows.Shapes.Ellipse>("Signal").Fill=bypass?gold:mint;
        Txt("Detection").Text=detected?(testing?"防窥中 · 测试暂时忽略规则":
            (usingWatch?"防窥中 · 观看规则":"防窥中 · 操控规则")):"未检测到防窥";
        Txt("RuleLabel").Text=detected?"本次使用的规则":"下次防窥时使用";
    }
    internal void History(string value){Txt("History").Text=value;}
    internal void Testing(bool active,string message){
        testing=active;
        Btn("Home").IsEnabled=Btn("LightTab").IsEnabled=Btn("Inspect").IsEnabled=!active;
        Find<FrameworkElement>("RoutePanel").IsEnabled=!active;
        foreach(string n in new string[]{"Automatic","Login","WatchBlack","ControlBlack","UseWatch","UseControl","Presets","Minutes","Seconds","MinLess","MinMore","SecLess","SecMore"})
            Find<FrameworkElement>(n).IsEnabled=!active;
        Btn("Test").Content=active?"停止测试":"开始测试";
        Find<ProgressBar>("Progress").Visibility=active?Visibility.Visible:Visibility.Collapsed;
        result=message;
        Validate();
    }
    internal void Countdown(int remaining,int total){
        Txt("TestText").Text="还需空闲 "+Preferences.Duration(remaining)+"。键鼠操作会重新计时，黑屏 5 秒后恢复。";
        Find<ProgressBar>("Progress").Value=100.0*(total-remaining)/total;
    }
    internal void Open(){
        View.Topmost=true;
        if(!View.IsVisible)View.Show();
        View.WindowState=WindowState.Normal;
        layout.Refresh();
        View.Activate();
        View.Dispatcher.BeginInvoke((Action)delegate{if(View.IsVisible){View.Activate();View.Topmost=false;}});
    }
    internal void Close(){View.Close();}
}
