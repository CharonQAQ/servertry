using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Preferences
{
    const string SettingsKey = @"Software\ZhuangSi";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "servertry";
    internal const int DefaultSeconds = -900;
    internal static string Command { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

    // A negative duration retains the chosen time when automatic mode is disabled.
    internal static int Read()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
        {
            object value = key == null ? null : key.GetValue("IdleSeconds");
            int seconds = value is int ? (int)value : DefaultSeconds;
            return seconds == 0 || seconds < -86400 || seconds > 86400 ? DefaultSeconds : seconds;
        }
    }

    internal static bool Login()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && String.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool AllowBlack(bool watch)
    {
        using(var key=Registry.CurrentUser.OpenSubKey(SettingsKey)){
            if(key==null)return watch;
            object value=key.GetValue(watch?"WatchBlack":"ControlBlack");
            if(value is int)return (int)value==1;
            return watch || Object.Equals(key.GetValue("AvoidUU"),0);
        }
    }
    internal static string LastAuto()
    {
        using(var key=Registry.CurrentUser.OpenSubKey(SettingsKey))
            return (key==null?null:key.GetValue("LastAuto") as string) ?? "暂无记录";
    }
    internal static string RecordAuto()
    {
        string when=DateTime.Now.ToString("yyyy-MM-dd  HH:mm:ss");
        try { using(var key=Registry.CurrentUser.CreateSubKey(SettingsKey)) key.SetValue("LastAuto",when); }
        catch (Exception) { return when+"（未保存）"; }
        return when;
    }
    internal static int ServerMinutes(){
        using(var key=Registry.CurrentUser.OpenSubKey(SettingsKey)){
            object value=key==null?null:key.GetValue("ServerMinutes");
            int n=value is int?(int)value:0;
            return n!=0 && n>=-1440 && n<=1440 ? n : -15;
        }
    }
    internal static int VirtualScale(){
        using(var key=Registry.CurrentUser.OpenSubKey(SettingsKey)){
            object n=key==null?null:key.GetValue("VirtualScale");
            return n is int && Array.IndexOf(ScaleRange.Choices,(int)n)>=0?(int)n:0;
        }
    }
    internal static void Save(int seconds, bool login, bool watchBlack, bool controlBlack, int serverMinutes=0,int virtualScale=-1)
    {
        if (seconds == 0 || seconds < -86400 || seconds > 86400)
            throw new ArgumentOutOfRangeException("seconds");
        using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey))
        {
            if (login != Login())
            {
                using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (login)
                    {
                        if (run.GetValue(Name) != null)
                            throw new InvalidOperationException("登录启动项中已有同名程序，请先检查原有的「servertry」启动项。");
                        run.SetValue(Name, Command, RegistryValueKind.String);
                    }
                    else run.DeleteValue(Name, false);
                }
            }
            key.SetValue("IdleSeconds", seconds, RegistryValueKind.DWord);
            key.SetValue("WatchBlack", watchBlack?1:0, RegistryValueKind.DWord);
            key.SetValue("ControlBlack", controlBlack?1:0, RegistryValueKind.DWord);
            if(serverMinutes!=0)key.SetValue("ServerMinutes",serverMinutes,RegistryValueKind.DWord);
            if(Array.IndexOf(ScaleRange.Choices,virtualScale)>=0)key.SetValue("VirtualScale",virtualScale,RegistryValueKind.DWord);
        }
    }

    internal static string Duration(int seconds)
    {
        int m = seconds / 60, s = seconds % 60;
        return (m > 0 ? m + " 分钟" : "") + (m > 0 && s > 0 ? " " : "") + (s > 0 ? s + " 秒" : "");
    }
}

internal sealed partial class RouteControl : Control
{
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr window,int id);
    internal Action ExitServer;
    bool registered;
    internal void Acquire(){
        if(registered)return;
        registered=RegisterHotKey(Handle,117,0x4007,(uint)Keys.F10);
        if(!registered)throw new InvalidOperationException("退出快捷键 Ctrl + Alt + Shift + F10 不可用，未开始接管。");
    }
    internal void Release(){
        if(registered){UnregisterHotKey(Handle,117);registered=false;}
    }
    protected override void WndProc(ref Message m){
        if(registered && m.Msg==0x312 && m.WParam.ToInt32()==117){ExitServer();return;}
        if(brightness && m.Msg==0x312 && (m.WParam.ToInt32()==118 || m.WParam.ToInt32()==119)){
            if(Adjust!=null)Adjust(m.WParam.ToInt32()==118?5:-5);return;
        }
        base.WndProc(ref m);
    }
}

internal sealed partial class TrayApp : ApplicationContext
{
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenu menu = new ContextMenu();
    readonly MenuItem pause, settingsItem, remoteInfo, watchItem, controlItem, useWatch, useControl;
    readonly RemoteGuard remote = new RemoteGuard();
    readonly System.Collections.Generic.Dictionary<int,MenuItem> presets =
        new System.Collections.Generic.Dictionary<int,MenuItem>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly System.Windows.Forms.Timer finishTest = new System.Windows.Forms.Timer { Interval = 5000 };
    readonly RouteControl dispatch = new RouteControl();
    readonly MenuItem exitServer;
    readonly RegisteredWaitHandle listener, settingsListener;
    readonly Icon moon;
    BlackScreen cover;
    OptionsForm options;
    RouteSession route;
    RouteSession releasedTest;
    DirectMarker marker;
    string lastTitle;
    int releaseStable;
    void ShowRouteState(){
        if(route==null || route.Trial)return;
        var output=route.Output;
        var title=route.Cancelled?"正在退出接管":output.Warning?output.Title:
            route.Direct?"虚拟屏直连测试":route.Reconnect?"回连检查进行中":output.Title;
        if(lastTitle!=title){
            lastTitle=title;
            remoteInfo.Visible=true;
            remoteInfo.Text=title;
            tray.Text="servertry · "+title+"\n按住 1+2+3，再按 Esc 退出";
        }
    }
    void ApplyPanelPreset(RouteSession session){
        if(session.NextBrightness<0 || !session.Plan.Original.PanelOnly || session.Trial || session.Reconnect)return;
        lights.SetPanel(session.Plan.Original.Keys[0],session.NextBrightness);
        session.NextBrightness=-1;
    }
    void CheckServerOutput(){
        if(route.Trial || route.Cancelled)return;
        ShowRouteState();
        var output=route.Output;
        if(output.Kind=="mirror" && !route.SwitchingPanel)ApplyPanelPreset(route);
        if(output.Warning)route.HadConflict=true;
        if(route.Alert.Sample(output))
            tray.ShowBalloonTip(6000,"servertry · "+output.Title,output.Advice,ToolTipIcon.Warning);
        if(!route.Direct || !route.Switched)return;
        try{
            if(marker==null || marker.IsDisposed)marker=new DirectMarker(route);
            marker.UpdateStatus(route);
        }catch(Exception){route.Reason="marker-error";route.Stop();}
    }
    bool routeSuspended;
    int seconds, serverMinutes;
    bool ServerAuto {get{return serverMinutes>0 && !remote.Active;}}
    int Delay {get{return ServerAuto?serverMinutes*60:seconds;}}
    void ReloadServer(){
        serverMinutes=RoutePolicy.Approved().Length>0?Preferences.ServerMinutes():-15;
        routeSuspended=false;
        Rearm();
    }
    bool paused, watchBlack, controlBlack, watching, testBlack;
    int testDelay;
    string testStarted;
    bool Bypass {get{return (guarded || (remote.Active && !(watching?watchBlack:controlBlack))) && testDelay==0;}}
    string RuleName {get{return watching?"观看规则":"操控规则";}}
    uint armedAt;
    volatile bool stopping;

    internal TrayApp(EventWaitHandle request, EventWaitHandle configure)
    {
        seconds = Preferences.Read();
        paused=Array.Exists(Environment.GetCommandLineArgs(),s=>s=="--paused");
        if(RoutePolicy.Approved().Length>0)serverMinutes=Preferences.ServerMinutes();
        watchBlack=Preferences.AllowBlack(true);
        controlBlack=Preferences.AllowBlack(false);
        moon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        tray.Icon = moon;
        IntPtr handle = dispatch.Handle;
        InitTools();
        tray.ContextMenu = menu;
        remoteInfo = menu.MenuItems.Add("UU 防窥中 · 已暂停自动黑屏");
        remoteInfo.Enabled = false;
        remote.Update(UuPrivacy.Visible());
        menu.MenuItems.Add("打开面板",delegate{Post(Settings);}).DefaultItem=true;
        menu.MenuItems.Add("键鼠共享",delegate{Post(delegate{Settings();if(options!=null)options.SelectPage("ShareTab");});});
        menu.MenuItems.Add("主机健康",delegate{Post(delegate{Settings();if(options!=null)options.SelectPage("HealthTab");});});
        menu.MenuItems.Add("任务守护",delegate{Post(delegate{Settings();if(options!=null)options.SelectPage("TasksTab");});});
        menu.MenuItems.Add("立即黑屏", delegate { Post(ShowBlack); });
        menu.MenuItems.Add("服务器模式…", delegate { Post(ServerSettings); });
        exitServer=menu.MenuItems.Add("退出服务器模式并恢复显示",delegate{Post(EndServer);});
        dispatch.ExitServer=EndServer;
        menu.MenuItems.Add("-");
        var durations=menu.MenuItems.Add("空闲黑屏时长");
        foreach (int minutes in new[] {1,3,5,10,15,30,60})
        {
            int value = minutes * 60;
            var item = new MenuItem("空闲 " + minutes + " 分钟后黑屏", delegate { Post(delegate { Preset(value); }); });
            presets.Add(value, item);
            durations.MenuItems.Add(item);
        }
        menu.MenuItems.Add("-");
        settingsItem = menu.MenuItems.Add("设置…", delegate { Post(PhysicalSettings); });
        AddPresets();
        var rules=menu.MenuItems.Add("UU 自动黑屏规则");
        watchItem=rules.MenuItems.Add("观看模式下自动黑屏",delegate{ToggleRule(true);});
        controlItem=rules.MenuItems.Add("远程操控时自动黑屏",delegate{ToggleRule(false);});
        rules.MenuItems.Add("-");
        useWatch=rules.MenuItems.Add("使用观看规则",delegate{SelectMode(true);});
        useControl=rules.MenuItems.Add("使用操控规则",delegate{SelectMode(false);});
        useWatch.RadioCheck=useControl.RadioCheck=true;
        pause = new MenuItem();
        pause.Click += delegate { paused = !paused; Rearm(); };
        menu.MenuItems.Add(pause);
        menu.MenuItems.Add("-");
        menu.MenuItems.Add("退出 servertry", delegate { Post(ExitThread); });
        tray.MouseClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left) Post(Settings);
        };
        Rearm();
        tray.Visible = true;
        BeginOperations();
        listener = ThreadPool.RegisterWaitForSingleObject(request, delegate { Post(ShowBlack); }, null, Timeout.Infinite, false);
        settingsListener = ThreadPool.RegisterWaitForSingleObject(configure, delegate { Post(Settings); }, null, Timeout.Infinite, false);
        timer.Tick += delegate { CheckIdle(); };
        finishTest.Tick += delegate {
            finishTest.Stop();
            if (testBlack && cover!=null) cover.Close();
        };
        timer.Start();
    }

    void Post(MethodInvoker action)
    {
        try { if (!stopping) dispatch.BeginInvoke(action); }
        catch (InvalidOperationException) { /* dispatch handle disposed on shutdown */ }
    }

    void Preset(int value)
    {
        if (stopping) return;
        try
        {
            Preferences.Save(value, Preferences.Login(), watchBlack, controlBlack);
            if (options != null) options.Close();
            seconds = value;
            paused = false;
            Rearm();
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "servertry · 未能保存时长", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void ToggleRule(bool watch)
    {
        try {
            bool nextWatch=watch?!watchBlack:watchBlack;
            bool nextControl=watch?controlBlack:!controlBlack;
            Preferences.Save(seconds,Preferences.Login(),nextWatch,nextControl);
            watchBlack=nextWatch;
            controlBlack=nextControl;
            if(options!=null)
                options.Find<System.Windows.Controls.CheckBox>(watch?"WatchBlack":"ControlBlack").IsChecked=watch?watchBlack:controlBlack;
            ApplyRules();
        } catch(Exception ex){MessageBox.Show(ex.Message,"servertry · 保存失败");}
    }

    void SelectMode(bool watch)
    {
        watching=watch;
        if(options!=null)options.SelectMode(watch);
        ApplyRules();
    }

    void ApplyRules()
    {
        if(Bypass && !manualBlack && cover!=null)cover.Close();
        Rearm();
    }

    void Rearm()
    {
        armedAt = Idle.Now;
        exitServer.Visible=route!=null && !route.Trial;
        foreach (var pair in presets) pair.Value.Checked = pair.Key == seconds;
        settingsItem.Text = "设置…" + (seconds < 0 ? "（自动黑屏已关闭）" :
            presets.ContainsKey(seconds) ? "" : "（" + Preferences.Duration(seconds) + "）");
        foreach(var pair in presets)pair.Value.Enabled=!ServerAuto && testDelay==0 && route==null && releasedTest==null;
        pause.Enabled = route==null && releasedTest==null && (paused || seconds > 0 || serverMinutes>0);
        pause.Text = paused ? "恢复自动计时" : "暂停自动计时";
        watchItem.Checked=watchBlack;
        controlItem.Checked=controlBlack;
        useWatch.Checked=watching;
        useControl.Checked=!watching;
        watchItem.Enabled=controlItem.Enabled=useWatch.Enabled=useControl.Enabled=testDelay==0;
        remoteInfo.Visible = remote.Active || testDelay>0 || ServerAuto;
        remoteInfo.Text=testDelay>0?"单次测试中 · 暂时忽略 UU":
            ServerAuto?(paused||routeSuspended?"自动接管已暂停":"服务器模式 · 空闲 "+Preferences.Duration(Delay)+" 后接管"):
            "UU "+RuleName+((Bypass||paused||seconds<0)?" · 自动黑屏暂停":" · 按空闲时间黑屏");
        tray.Text = "servertry · " + (testDelay>0?"单次测试中": paused ? "已暂停" :
            ServerAuto?(routeSuspended?"自动接管暂停，请重新检查":"空闲 "+Preferences.Duration(Delay)+" 后接管"):
            seconds < 0 ? "自动黑屏已关闭" :
            Bypass ? "UU "+RuleName+" · 已暂停自动黑屏" :
            "空闲 " + Preferences.Duration(seconds) + " 后黑屏") + "\n右键打开设置";
        if(guarded && testDelay==0){
            remoteInfo.Visible=true;remoteInfo.Text="远程避让 · 自动化已暂停";
            tray.Text="servertry · 远程避让中";
        }
        lastTitle=null;
        if(exitServer.Visible)ShowRouteState();
        else if(releasedTest!=null){
            remoteInfo.Visible=true;
            remoteInfo.Text="等待 UU 释放显示";
            tray.Text="servertry · 等待 UU 释放显示";
        }
        RefreshStatus(0);
    }

    void RefreshStatus(int remaining)
    {
        if(options==null)return;
        string state=route!=null && route.Reconnect?
            (route.Cancelled?"正在结束回连测试":route.DisconnectSeconds>0?
                "UU 已断开 · "+Math.Min(route.DisconnectSeconds,route.Remaining)+" 秒后恢复":
                (route.Direct?"直连测试 · 剩余 ":"回连检查 · 剩余 ")+TimeSpan.FromSeconds(route.Remaining).ToString(@"mm\:ss")):
            testDelay>0?"单次测试中 · 临时忽略 UU":
            route!=null?(route.Trial?"本机试切中":"服务器模式运行中"):
            releasedTest!=null?"等待 UU 释放显示":
            guarded?"远程避让中 · 自动化已暂停":
            paused?"计时已暂停":
            options.Inspecting?"查看服务器设置中 · 计时暂停":
            ServerAuto?(routeSuspended?"自动接管暂停 · 请重新检查":"空闲 "+Preferences.Duration(remaining>0?remaining:Delay)+" 后接管"):
            seconds<0?"仅手动黑屏":
            Bypass?"UU "+RuleName+" · 已暂停自动黑屏":
            remaining>0?"还需空闲 "+Preferences.Duration(remaining)+" 后黑屏":
            "空闲 "+Preferences.Duration(seconds)+" 后黑屏";
        options.QuickState(paused,Delay,ServerAuto,pause.Enabled);
        options.Display(state,remote.Active,Bypass,watching);
        if(route!=null && !route.Trial)options.LiveRoute(route,remote.Active);
    }

    void SetTest(int delay)
    {
        if (delay>0 && options!=null) {
            testDelay=delay;
            options.Testing(true,"");
            options.Countdown(delay,delay);
        } else {
            testDelay=0;
            if(options!=null)options.Testing(false,"已停止测试，原设置已恢复。");
        }
        Rearm();
    }

    void CheckIdle()
    {
        if (stopping) return;
        CheckTools();
        PollOperations();
        if (remote.Update(UuPrivacy.Visible()))
        {
            if(!remote.Active){
                watching=false;
                if(options!=null)options.SelectMode(false);
            }
            if(testDelay==0)ApplyRules();
            if(options!=null && options.Inspecting && route==null)options.ScanRoute(null);
        }
        if(route!=null){
            if(remote.Active)route.SawUU=true;
            if(remote.Active && route.Trial && !route.Cancelled)route.Stop();
            CheckRoute();
            if(route!=null){CheckServerOutput();RefreshStatus(0);}
            return;
        }
        if(releasedTest!=null){CheckReleasedDisplay();RefreshStatus(0);return;}
        if (cover != null) return;
        if(testDelay==0 && options!=null && (options.Inspecting || options.ConfirmingLayout || options.Sharing || options.ViewingShare)){RefreshStatus(0);return;}
        if (testDelay==0 && (Bypass || paused || Delay < 0 || (ServerAuto && routeSuspended))) {RefreshStatus(0);return;}
        uint last;
        if (!Idle.TryRead(out last))return;
        int duration=testDelay>0?testDelay:Delay;
        uint now=Idle.Now;
        uint elapsed=Math.Min(unchecked(now-last),unchecked(now-armedAt));
        int remaining=duration-(int)(elapsed/1000);
        RefreshStatus(remaining);
        if(testDelay>0 && options!=null)options.Countdown(Math.Max(1,remaining),duration);
        if (Idle.Due(now, last, armedAt, (uint)duration * 1000u)){
            if(testDelay==0 && ServerAuto)AutoRoute();
            else OpenCover(testDelay>0);
        }
    }

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr handle, int command);

    static void Reveal(Form form)
    {
        if (!form.Visible) form.Show();
        if (form.WindowState != FormWindowState.Normal) form.WindowState = FormWindowState.Normal;
        ShowWindow(form.Handle, 5); // SW_SHOW also handles an inherited hidden launch.
        form.BringToFront();
        form.Activate();
    }

    void ServerSettings(){Settings();if(options!=null)options.ShowPage(true);}
    void PhysicalSettings(){Settings();if(options!=null)options.SelectPage("GeneralTab");}
    void Settings()
    {
        if (stopping) return;
        try
        {
            if (cover != null) cover.Close();
            if (options == null)
            {
                var panel = new OptionsForm(seconds, Preferences.Login(), watchBlack, controlBlack, watching, moon);
                options = panel;
                ShowOperations();
                Collect();
                panel.LightsPanel=lights;
                panel.OnBlack=ShowBlack;
                panel.OnPause=delegate{if(pause.Enabled)pause.PerformClick();};
                lights.Refresh();
                panel.OnTest=SetTest;
                panel.OnRearm=ReloadServer;
                panel.OnExitRoute=EndServer;
                panel.PageChanged=Rearm;
                panel.OnRoute=delegate(DisplayPlan plan,bool trial,bool reconnect,bool direct){
                    if(remote.Active || route!=null || releasedTest!=null || cover!=null || testDelay!=0)
                        throw new InvalidOperationException("远程连接或其他测试尚未结束。");
                    StartServer(plan,trial,reconnect,direct);
                };
                panel.View.Closed += delegate {
                    if (options == panel) options = null;
                    if(route!=null && route.Trial)route.Stop();
                    testDelay=0;
                    if(testBlack && cover!=null)cover.Close();
                    if (panel.Saved)
                    {
                        seconds = panel.Seconds;
                        watchBlack=panel.WatchBlack;
                        controlBlack=panel.ControlBlack;
                        watching=panel.Watching;
                        lights.Configure(LightOptions.Load());
                        ApplyTools();
                        ReloadOperations();
                        if(route==null)ReloadServer();
                    }
                    if(panel.Saved)ApplyRules(); else Rearm();
                };
            }
            RefreshStatus(0);
            options.Open();
        }
        catch (Exception e)
        {
            if (options != null) { options.Close(); options = null; }
            MessageBox.Show(e.Message, "servertry · 无法打开设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void ShowBlack()
    {
        if (stopping) return;
        if (route!=null) { ServerSettings();return; }
        if (cover != null) { Reveal(cover); return; }
        if(testDelay>0)SetTest(0);
        OpenCover(false,true);
    }

    void StartServer(DisplayPlan plan,bool trial,bool reconnect,bool direct=false){
        if(!trial)dispatch.Acquire();
        try{
            route=new RouteSession(plan,trial,reconnect,direct);
            if(!trial)StartChord(route);
        }catch{
            if(route!=null)route.Stop();
            StopChord();dispatch.Release();throw;
        }
        releaseStable=0;
        Rearm();
    }
    void EndServer(){
        if(route==null || route.Trial || route.Cancelled)return;
        StopChord();
        route.Reason="manual";
        route.Stop();
        RefreshStatus(0);
    }
    void AutoRoute(){
        try{
            var api=new DisplayApi();
            var plan=DisplayPlan.Inspect(api);
            if(plan.Ready && plan.Key==RoutePolicy.Approved()){
                if(plan.Original.PanelOnly)plan.VirtualScale=Preferences.VirtualScale();
                StartServer(plan,false,false);
                return;
            }
            if(api.Blocked() || (plan.Original!=null && plan.Original.Has("UU"))){
                Rearm();
                return;
            }
        }catch(Exception){}
        SuspendRoute();
    }
    void SuspendRoute(string message=null){
        routeSuspended=true;
        Rearm();
        tray.ShowBalloonTip(5000,"servertry",message??"自动接管已暂停。请检查服务器模式并重新保存设置。",ToolTipIcon.Warning);
    }
    void OpenCover(bool testing, bool manual=false)
    {
        manualBlack=manual;
        testBlack=testing;
        cover = new BlackScreen();
        cover.FormClosed += delegate {
            cover = null;
            if(testBlack){
                finishTest.Stop();
                testBlack=false;
                testDelay=0;
                if(options!=null)options.Testing(false,"测试于 "+testStarted+" 触发黑屏，已恢复原设置。");
            }
            Rearm();
        };
        Reveal(cover);
        if(testing){
            testStarted=DateTime.Now.ToString("HH:mm:ss");
            finishTest.Start();
        }
        else if(!manual){
            string last=Preferences.RecordAuto();
            if(options!=null)options.History(last);
        }
    }

    void CheckReleasedDisplay(){
        var done=releasedTest;
        if(remote.Active){releaseStable=0;return;}
        try{
            var api=new DisplayApi();
            if(api.Blocked() || api.Query(false).Has("UU")){releaseStable=0;return;}
            if(++releaseStable<2)return;
            int result;
            if(!RouteWorker.FollowRelease(api,done.Plan,out result)){releaseStable=0;return;}
            releasedTest=null;
            if(result==RouteWorker.Success && done.Reason=="manual")ApplyPanelPreset(done);
            paused=true;Rearm();
            string line=RoutePolicy.RecordCheck((done.Direct?"直连测试 · ":"")+"UU 释放显示 · "+(result==RouteWorker.Success?
                "原屏幕与分辨率已恢复":result==RouteWorker.ScaleUnverified?ScaleWarning:"未能确认原分辨率，请核对显示设置"));
            if(result!=RouteWorker.Success)tray.ShowBalloonTip(6000,"servertry",line,ToolTipIcon.Warning);
            if(options!=null){if(options.Inspecting)options.ScanRoute(line);options.CheckResult(line);}
        }catch(Exception){releaseStable=0;}
    }

    const string ScaleWarning="内屏已接入，缩放未核实。请检查 Windows 设置中的「系统 → 屏幕」。";
    void CheckRoute()
    {
        int code;
        var done=route;
        if(!done.Poll(out code))return;
        route=null;
        if(marker!=null){marker.Dispose();marker=null;}
        StopChord();dispatch.Release();
        if(!done.Trial){
            paused=true;
            releaseStable=0;
            if(done.Switched)try{
                var api=new DisplayApi();
                var current=api.Query(false);
                if(current.Has("UU") || (api.Blocked() && (code==RouteWorker.ScaleUnverified || !done.Plan.Original.Restored(current))))releasedTest=done;
            }catch(Exception){if(done.SawUU)releasedTest=done;}
        }
        Rearm();
        if(done.Reconnect){
            string reason=!done.Switched?"未完成接管":
                done.Reason=="disconnected"?"断开 15 秒后结束":
                done.Reason=="marker-error"?"标记窗口异常，已停止测试":
                done.Reason=="confirmed"?"已点击直连标记":
                done.Reason=="timeout"?(done.Direct?"90 秒到时，未收到点击":"10 分钟到时"):
                done.Reason=="manual"?"手动退出":
                done.Reason=="heartbeat-timeout"?"设置界面超过 6.5 秒未响应，已停止测试":
                done.Reason=="parent-stop"?"托盘已停止本次测试":
                done.Reason=="changed"?"显示布局变化":"测试中止";
            if(done.SawUU)reason+=" · 曾检测到 UU 显示信号";
            if(done.Direct)reason="直连测试 · "+reason;
            if(done.HadConflict)reason+=" · 输出曾变化";
            string outcome="未核实恢复结果，请检查内屏";
            try{
                var now=new DisplayApi().Query(false);
                if(now.Has("UU")){
                    outcome="已保留 UU 显示";
                    releasedTest=done;
                }
                else if(code==RouteWorker.ScaleUnverified)outcome=ScaleWarning;
                else if(done.Plan.Original.Restored(now))outcome="原屏幕与分辨率已恢复";
                else if(now.Physical)outcome="实体屏已接入，请核对布局";
            }catch(Exception){}
            string result=RoutePolicy.RecordCheck(reason+" · "+outcome);
            if(options!=null){
                options.TrialEnded(null,"测试已结束。确认能正常操作后，可在托盘恢复自动计时。");
                options.CheckResult(result);
            }
            tray.ShowBalloonTip(7000,"servertry · 回连测试结束",result+"\n已暂停自动计时，右键托盘可恢复。",ToolTipIcon.Info);
        }else if(done.Trial){
            if(options!=null){
                bool ok=code==RouteWorker.Success && done.Switched && !done.Cancelled;
                options.TrialEnded(ok?done.Plan.Key:null,ok?
                    "只有确认实体屏恢复、桌面显示正常，才点击“确认恢复并启用”。":
                    code==RouteWorker.ScaleUnverified?ScaleWarning:
                    done.Reason=="input"?"检测到键鼠操作，已提前结束试切。":
                    "试切未完成。未启用新的接管配置。（"+code+" "+done.Reason+"）");
            }
        }else{
            bool normal=code==RouteWorker.Success || (code==RouteWorker.Interrupted && done.Reason=="manual");
            if(normal && releasedTest==null && done.Reason=="manual")ApplyPanelPreset(done);
            if(!normal && releasedTest==null)SuspendRoute(code==RouteWorker.ScaleUnverified?ScaleWarning:done.Reason=="heartbeat-timeout"?
                "界面失去响应，接管已停止。请核对内屏。":"接管已停止，请检查实体屏和显示布局。");
            if(options!=null && (options.Inspecting || options.RouteActive))
                options.TrialEnded(null,releasedTest!=null?"等待 UU 释放显示。":code==RouteWorker.ScaleUnverified?ScaleWarning:normal?"已退出服务器模式，自动计时暂停。":"接管已中止，请检查实体屏。");
        }
        RefreshStatus(0);
        if(code==RouteWorker.RecoveryNeeded)
            tray.ShowBalloonTip(8000,"servertry","未能验证原布局已恢复，请检查 Windows 显示设置。",ToolTipIcon.Error);
    }

    protected override void ExitThreadCore()
    {
        stopping = true;
        if(options!=null)options.EndShare();
        EndOperations();
        lights.Close();dispatch.Bind(false);
        StopChord();dispatch.Release();
        if(route!=null)route.Stop();
        timer.Stop();
        if(marker!=null){marker.Dispose();marker=null;}
        if (cover != null) cover.Close();
        if (options != null) options.Close();
        tray.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !dispatch.IsDisposed)
        {
            stopping = true;
        if(options!=null)options.EndShare();
            listener.Unregister(null);
            settingsListener.Unregister(null);
            timer.Dispose();
            finishTest.Dispose();
            tray.Dispose();
            menu.Dispose();
            StopChord();dispatch.Dispose();
            if (moon != SystemIcons.Application) moon.Dispose();
        }
        base.Dispose(disposing);
    }
}
