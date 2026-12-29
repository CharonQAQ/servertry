using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class RoutePolicy
{
    const string Key=@"Software\ZhuangSi";
    internal static string LastCheck(){
        using(var k=Registry.CurrentUser.OpenSubKey(Key))
            return k==null?"":k.GetValue("LastCheck5") as string??"";
    }
    internal static string RecordCheck(string result){
        string line=DateTime.Now.ToString("MM-dd HH:mm:ss")+"  "+result;
        try{using(var k=Registry.CurrentUser.CreateSubKey(Key))k.SetValue("LastCheck5",line);}
        catch(Exception){return line+"（记录未保存）";}
        return line;
    }
    internal static string Approved(){
        using(var k=Registry.CurrentUser.OpenSubKey(Key))
            return k==null?"":k.GetValue("VerifiedDisplayRoute") as string??"";
    }
    internal static void Set(string layout){
        using(var k=Registry.CurrentUser.CreateSubKey(Key)){
            k.SetValue("ServerMinutes",-Math.Abs(Preferences.ServerMinutes()),RegistryValueKind.DWord);
            if(String.IsNullOrEmpty(layout))k.DeleteValue("VerifiedDisplayRoute",false);
            else k.SetValue("VerifiedDisplayRoute",layout,RegistryValueKind.String);
        }
    }
}

internal sealed class ReconnectClock
{
    internal const int GraceSeconds=15;
    internal bool Seen;
    long lostAt=-1;
    // A missing UU window alone is not enough: its display may still be active.
    internal int Sample(long ms,bool present){
        if(present){Seen=true;lostAt=-1;return -1;}
        if(!Seen)return -1;
        if(lostAt<0)lostAt=ms;
        return Math.Max(0,GraceSeconds-(int)((ms-lostAt)/1000));
    }
}

// Losing the parent's pipe causes
// rollback. The parent also retains a snapshot for an abnormal worker exit.
internal static class RouteWorker
{
    internal const int ReconnectLimitMs=10*60*1000, DirectLimitMs=90000, ClickGraceMs=15000;
    static volatile bool received;
    internal const int Success=0, Refused=11, Failed=12, Changed=13, RecoveryNeeded=14, Interrupted=15, ScaleUnverified=16;
    static volatile bool stop;
    static int panelCommand;
    static int pulse;
    static int PulseAge(){return unchecked(Environment.TickCount-Volatile.Read(ref pulse));}
    static bool End(){return stop || PulseAge()>6500;}
    static void Listen(){
        try{
            string message;
            while((message=Console.ReadLine())!=null){
                if(message=="confirmed")received=true;
                else if(message=="panel-on" || message=="panel-off")Interlocked.Exchange(ref panelCommand,message=="panel-on"?1:-1);
                else if(message!="ping")break;
                Volatile.Write(ref pulse,Environment.TickCount);
            }
        }catch(IOException){}
        finally{stop=true;}
    }
    internal static int Run(){
        try{
            if(!Console.IsInputRedirected || !Console.IsOutputRedirected)return Refused;
            // A UTF-8 parent may prefix the first pipe message with a BOM.
            // The child has no attached console and may inherit a different code page.
            Console.InputEncoding=new UTF8Encoding(false);
            var command=(Console.ReadLine()??"").TrimStart('\uFEFF');
            if(command!="test" && command!="idle" && command!="reconnect" && command!="direct")return Refused;
            string expected=Console.ReadLine();
            if(String.IsNullOrEmpty(expected) || (command!="test" && RoutePolicy.Approved()!=expected))return Refused;
            int panelScale,virtualScale;
            if(!Int32.TryParse(Console.ReadLine(),out panelScale) || !Int32.TryParse(Console.ReadLine(),out virtualScale)
                || Array.IndexOf(ScaleRange.Choices,virtualScale)<0)return Refused;
            pulse=Environment.TickCount;
            new Thread(Listen){IsBackground=true}.Start();
            var api=new DisplayApi();
            var plan=DisplayPlan.Inspect(api);
            if(!plan.Ready || plan.Key!=expected || plan.PanelScale!=panelScale || End())return Refused;
            plan.VirtualScale=virtualScale;
            var elapsed=Stopwatch.StartNew();
            return Execute(api,plan,delegate{
                Console.WriteLine("ready");Console.Out.Flush();
                return Watch(api,plan,command,elapsed);
            });
        }catch(Exception e){return Report("worker-"+e.GetType().Name,Failed);}
    }
    static int Report(string reason,int code){
        try{Console.WriteLine(reason);Console.Out.Flush();}catch(IOException){}
        return code;
    }
    static int Watch(DisplayApi api,DisplayPlan plan,string command,Stopwatch elapsed){
        bool trial=command=="test",direct=command=="direct",reconnect=command=="reconnect";
        long deadline=direct?DirectLimitMs:ReconnectLimitMs;
        bool confirmed=false;
        string lastLayout="";
        var timer=new ReconnectClock();
        int previous=-1;
        var sw=Stopwatch.StartNew();
        long nextCheck=1000;
        uint last=0;
        if(trial && !Idle.TryRead(out last))return Interrupted;
        bool uuOwned=false,mirroring=false,rescale=false;
        int stable=0,errors=0;
        while(true){
            Thread.Sleep(200);
            if(End())return Report(stop?"parent-stop":"heartbeat-timeout",Interrupted);
            int request=Interlocked.Exchange(ref panelCommand,0);
            if(request!=0 && command=="idle"){
                bool desired=request>0;
                bool success=false;
                try{
                    if(desired!=mirroring && !uuOwned && RoutePolicy.Approved()==plan.Key)
                        success=SwitchPanel(api,plan,desired,End);
                }catch(Exception){}
                if(success){mirroring=desired;rescale=!desired;}
                Report(success?(desired?"panel-on":"panel-off"):"panel-failed",0);
                lastLayout="";nextCheck=0;
            }
            if(direct && received && !confirmed){
                confirmed=true;
                deadline=Math.Min(deadline,elapsed.ElapsedMilliseconds+ClickGraceMs);
            }
            if((direct || reconnect) && elapsed.ElapsedMilliseconds>=deadline)return Report(confirmed?"confirmed":"timeout",Success);
            if(trial){
                if(api.Blocked())return Report("remote",Interrupted);
                uint tick;
                if(!Idle.TryRead(out tick))return Interrupted;
                if(tick!=last && sw.ElapsedMilliseconds>850)return Report("input",Interrupted);
                last=tick;
                if(elapsed.ElapsedMilliseconds>=10000)return Success;
            }
            if(sw.ElapsedMilliseconds>=nextCheck){
                nextCheck=sw.ElapsedMilliseconds+1000;
                DisplayMap current;
                try{current=api.Query(false);errors=0;}
                catch(Exception){
                    if(timer.Seen)timer.Sample(sw.ElapsedMilliseconds,true);
                    if(previous>0){Report("grace=-1",0);previous=-1;}
                    if(!trial){lastLayout=OutputState.Unknown.Wire();Report(lastLayout,0);}
                    if(++errors>=5)return Failed;continue;
                }
                if(!trial){
                    var snapshot=OutputState.From(plan,current);
                    if(mirroring && plan.Mirrored(current))snapshot=new OutputState("mirror",snapshot.Detail);
                    string layout=snapshot.Wire();
                    if(layout!=lastLayout){lastLayout=layout;Report(layout,0);}
                }
                if(current.Has("UU") && !trial && !uuOwned)Report("uu-owner",0);
                if(reconnect){
                    int left=timer.Sample(sw.ElapsedMilliseconds,current.Has("UU") || api.UuSignal());
                    if(left==0)return Report("disconnected",Success);
                    if(left!=previous){Report("grace="+left,0);previous=left;}
                }
                if(!trial && current.Has("UU")){
                    mirroring=false;uuOwned=true;stable=0;rescale=true;
                    continue;
                }
                if(mirroring && plan.Mirrored(current)){stable=0;continue;}
                if(plan.IsTarget(current)){
                    mirroring=false;
                    if(rescale && !api.Blocked() && !End()){
                        rescale=false;
                        ApplyVirtualScale(api,plan);
                    }
                    if(uuOwned)Report("vdd-owner",0);
                    uuOwned=false;stable=0;
                    continue;
                }
                if(uuOwned && (current.Layout==plan.Original.Layout || plan.KnownClone(current))){
                    if(api.Blocked()){stable=0;continue;}
                    if(++stable<3)continue;
                    if(End() || ((direct || reconnect) && elapsed.ElapsedMilliseconds>=deadline))return Interrupted;
                    if(!ResumeAfterUU(api,plan))return Changed;
                    uuOwned=false;stable=0;Report("vdd-owner",0);
                    continue;
                }
                if(!trial && ++stable<3)continue;
                return Report("changed",Changed);
            }
        }
    }
    internal static bool SwitchPanel(DisplayApi api,DisplayPlan plan,bool enable,Func<bool> end){
        if(!plan.Ready || !plan.Original.PanelOnly || plan.AutomaticMode || end() || api.Blocked())return false;
        var live=api.Query(false);
        if(!enable && !plan.Mirrored(live))return false;
        var target=enable?plan.MirrorRequest(live):plan.Target;
        if(target==null || api.Config(target,false,false)!=0 || api.Config(plan.Original,false,false)!=0 ||
            api.Config(plan.Target,false,false)!=0 || api.Blocked() || end())return false;
        var check=api.Query(false);
        if(check.Layout!=live.Layout || (enable?plan.MirrorRequest(check)==null:!plan.Mirrored(check)) ||
            end() || api.Blocked() || api.Config(target,true,false)!=0)return false;
        for(int i=0;i<15;i++){
            if(i>0)Thread.Sleep(150);
            if(end() || api.Blocked())return false;
            try{check=api.Query(false);}catch(Exception){continue;}
            if(check.Has("UU"))return false;
            if(enable?plan.Mirrored(check):plan.IsTarget(check) && check.DesktopSize(0)==plan.Original.DesktopSize(0))return true;
        }
        // Only undo an unconfirmed pair that we just requested. Leave other software's layouts alone.
        if(enable && plan.IsPanelPair(check) && !end() && !api.Blocked() &&
            api.Config(plan.Target,false,false)==0 && plan.IsPanelPair(api.Query(false)) && !end() && !api.Blocked())
            api.Config(plan.Target,true,false);
        return false;
    }
    internal static bool ResumeAfterUU(DisplayApi api,DisplayPlan plan){
        if(End() || api.Blocked() || RoutePolicy.Approved()!=plan.Key)return false;
        var current=api.Query(false);
        if(plan.KnownClone(current)){
            if(api.Config(plan.Target,false,plan.AutomaticMode)!=0 || api.Blocked() || End() ||
                !plan.KnownClone(api.Query(false)))return false;
            return api.Config(plan.Target,true,plan.AutomaticMode)==0;
        }
        var next=DisplayPlan.Inspect(api);
        if(!next.Ready || next.Key!=plan.Key || RoutePolicy.Approved()!=plan.Key ||
            End() || api.Blocked() || next.Original.Layout!=plan.Original.Layout)return false;
        // UU can reattach between validation and apply. Never replace that new layout.
        return api.Config(plan.Target,false,plan.AutomaticMode)==0 && !api.Blocked() &&
            api.Query(false).Layout==plan.Original.Layout && !End() && !api.Blocked() &&
            api.Config(plan.Target,true,plan.AutomaticMode)==0;
    }
    static void ApplyVirtualScale(DisplayApi api,DisplayPlan plan){
        if(plan.VirtualScale>0)Report(RouteScale.Apply(api,plan,false)?"scale-ok":"scale-skipped",0);
    }
    internal static int Execute(DisplayApi api,DisplayPlan plan,Func<int> wait){
        if(!plan.Ready || api.Blocked() || !plan.Original.Restored(api.Query(false)))return Refused;
        if(plan.Original.PanelOnly && plan.PanelScale!=api.Scale(plan.Original))return Refused;
        int code=Failed;
        bool applied=false;
        try{
            int status=api.Config(plan.Target,true,plan.AutomaticMode);
            if(status!=0)return Report("apply-"+status,Failed);
            applied=true;
            // A successful CCD apply may still be publishing the new display paths.
            // Wait for the exact approved target, without issuing another apply.
            string reason="query";
            for(int i=0;i<13;i++){
                if(i!=0)Thread.Sleep(120);
                DisplayMap now;
                try{now=api.Query(false);}
                catch(Exception e){reason="query-"+e.GetType().Name;continue;}
                if(plan.IsTarget(now)){
                    if(!plan.AutomaticMode && now.DesktopSize(0)!=plan.Target.DesktopSize(0)){
                        reason="size-mismatch";continue;
                    }
                    ApplyVirtualScale(api,plan);
                    code=wait();break;
                }
                reason="paths-"+String.Join("+",now.Kinds);
                if(now.Has("UU") || now.Physical && now.Layout!=plan.Original.Layout)break;
            }
            if(code==Failed)Report(reason,code);
        }catch(Exception e){code=Report("switch-"+e.GetType().Name,Failed);}
        finally{
            if(applied){
                int restored=Restore(api,plan);
                if(restored!=Success)code=restored;
            }
        }
        return code;
    }
    internal static int Restore(DisplayApi api,DisplayPlan plan){
        if(plan==null || !plan.Ready)return Refused;
        int result=RestoreLayout(api,plan);
        if(result==Success && !RouteScale.Apply(api,plan,true))return ScaleUnverified;
        return result;
    }
    static int RestoreLayout(DisplayApi api,DisplayPlan plan){
        try{
            var now=api.Query(false);
            if(plan.KnownClone(now) || plan.Mirrored(now))return RestorePanel(api,plan);
            if(now.Layout==plan.Original.Layout){
                if(plan.Original.Restored(now))return Success;
                // UU may have restored the correct screens at its streaming resolution.
                // Only reapply the saved mode to the unchanged set of displays.
                return RestoreSize(api,plan.Original);
            }
            // A separate session (e.g. UU) or user may have taken over.
            if(now.Count!=0 && !plan.IsTarget(now))return Changed;
        }catch(Exception){}
        for(int retry=0;retry<3;retry++){
            try{
                var check=api.Query(false);
                if(plan.Original.Restored(check))return Success;
                if(plan.KnownClone(check))return RestorePanel(api,plan);
                if(check.Layout==plan.Original.Layout)return RestoreSize(api,plan.Original);
                if(check.Count!=0 && !plan.IsTarget(check))return Changed;
                var map=retry==0?plan.Original:plan.Original.Flexible();
                if(retry==2){
                    int index=Array.IndexOf(map.Kinds,"内屏");
                    if(index<0)index=Array.IndexOf(map.Kinds,"实体屏");
                    if(index<0)break;
                    map=map.Select(index);
                }
                if(api.Config(map,false,retry!=0)==0 && api.Query(false).Layout==check.Layout &&
                    api.Config(map,true,retry!=0)==0){
                    var current=api.Query(false);
                    if(plan.KnownClone(current))return RestorePanel(api,plan);
                    if(plan.Original.Restored(current))return Success;
                    if(current.Layout==plan.Original.Layout)return RestoreSize(api,plan.Original);
                    if(current.Physical || current.Has("UU"))return Changed;
                }
            }catch(Exception){}
            Thread.Sleep(350);
        }
        return RecoveryNeeded;
    }
    static int RestorePanel(DisplayApi api,DisplayPlan plan){
        try{
            if(api.Blocked() || api.Config(plan.Original,false,false)!=0)return Changed;
            var pair=api.Query(false);
            if((!plan.KnownClone(pair) && !plan.Mirrored(pair)) || api.Blocked())return Changed;
            if(api.Config(plan.Original,true,false)!=0)return Changed;
            for(int n=0;n<8;n++){
                if(n>0)Thread.Sleep(150);
                var live=api.Query(false);
                if(plan.Original.Restored(live))return Success;
                if(live.Has("UU"))break;
            }
        }catch(Exception){}
        return Changed;
    }
    static int RestoreSize(DisplayApi api,DisplayMap original){
        try{
            if(api.Blocked() || !original.SameDesktop(original))return Changed;
            if(api.Config(original,false,false)!=0)return Changed;
            var check=api.Query(false);
            if(check.Layout!=original.Layout || check.Has("UU") || api.Blocked())return Changed;
            if(original.Restored(check))return Success;
            if(api.Config(original,true,false)!=0)return Changed;
            for(int attempt=0;attempt<5;attempt++){
                if(attempt>0)Thread.Sleep(140);
                var live=api.Query(false);
                if(original.Restored(live))return Success;
                if(live.Has("UU"))return Changed;
            }
        }catch(Exception){}
        return Changed;
    }
    // UU can temporarily replace the test desktop and put it back on release.
    // Never overwrite another layout, including a new physical configuration.
    internal static bool FollowRelease(DisplayApi api,DisplayPlan plan,out int result){
        result=Changed;
        if(api.Blocked())return false;
        var current=api.Query(false);
        if(current.Has("UU"))return false;
        if(plan.KnownClone(current) || plan.Mirrored(current) || current.Layout==plan.Original.Layout || plan.IsTarget(current)){
            result=Restore(api,plan);
            return !api.Blocked();
        }
        return true;
    }
}

internal sealed class RouteSession
{
    internal readonly DisplayPlan Plan;
    internal readonly bool Trial;
    internal readonly bool Reconnect;
    internal volatile string Reason;
    internal readonly bool Direct;
    internal volatile OutputState Output=OutputState.Pending;
    internal readonly RouteAlert Alert=new RouteAlert();
    internal bool Confirmed {get;private set;}
    internal bool HadConflict;
    long deadline;
    internal bool ConfirmDirect(DisplayApi api){
        if(!Direct || Confirmed || Cancelled || !Switched || Remaining==0)return false;
        try{
            if(Output.Kind!="solo" || OutputState.From(Plan,api.Query(false)).Kind!="solo" || api.Blocked())return false;
            Child.StandardInput.WriteLine("confirmed");
            deadline=Math.Min(deadline,watch.ElapsedMilliseconds+RouteWorker.ClickGraceMs);
            Confirmed=true;
            return true;
        }catch(Exception){return false;}
    }
    internal volatile bool UuOwns, SawUU;
    internal volatile bool SwitchingPanel,PanelFailed,ScaleSkipped;
    internal int NextBrightness=-1;
    internal bool CanSwitchPanel {
        get{return !Trial && !Reconnect && Switched && !Cancelled && !UuOwns && !SwitchingPanel &&
            Plan.Original.PanelOnly && !Plan.AutomaticMode && (Output.Kind=="solo" || Output.Kind=="mirror");}
    }
    internal bool RequestPanel(bool enable){
        if(!CanSwitchPanel || enable!=(Output.Kind=="solo"))return false;
        PanelFailed=false;SwitchingPanel=true;
        try{Child.StandardInput.WriteLine(enable?"panel-on":"panel-off");return true;}
        catch(Exception){SwitchingPanel=false;PanelFailed=true;return false;}
    }
    internal volatile int DisconnectSeconds=-1;
    internal int Remaining {get{return (int)Math.Max(0,(deadline-watch.ElapsedMilliseconds+999)/1000);}}
    internal readonly Process Child;
    internal string ElapsedText{get{return ((int)watch.Elapsed.TotalHours).ToString("00")+watch.Elapsed.ToString(@"\:mm\:ss");}}
    internal bool Switched;
    internal bool Cancelled;
    readonly Stopwatch watch=Stopwatch.StartNew();
    volatile bool activated;
    // A display change can starve the WinForms idle timer. During server mode
    // also ping from the UI dispatcher. No background thread can vouch
    // for a blocked UI. Parent exit, cancellation and the 6.5 s watchdog still apply.
    System.Windows.Threading.DispatcherTimer uiPulse;
    void SendPulse(){
        if(Cancelled || Child.HasExited){StopPulse();return;}
        if(Reconnect && Remaining==0){Reason=Confirmed?"confirmed":"timeout";Stop();return;}
        try{Child.StandardInput.WriteLine("ping");}catch(Exception){Stop();}
    }
    void StopPulse(){
        if(uiPulse!=null){uiPulse.Stop();uiPulse=null;}
    }
    internal RouteSession(DisplayPlan plan,bool test,bool reconnect=false,bool direct=false){
        if(!plan.Ready)throw new InvalidOperationException(plan.Reason);
        if(reconnect && (test || plan.Key!=RoutePolicy.Approved()))throw new InvalidOperationException("请先完成本机试切并确认恢复。");
        Plan=plan;Trial=test;Reconnect=reconnect;
        Direct=direct && reconnect;
        deadline=Direct?RouteWorker.DirectLimitMs:RouteWorker.ReconnectLimitMs;
        var info=new ProcessStartInfo(Application.ExecutablePath,"--display-worker"){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
            WindowStyle=ProcessWindowStyle.Hidden
        };
        Child=new Process{StartInfo=info};
        Child.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){
            if(e.Data=="ready")activated=true;
            else if(e.Data=="scale-skipped" || e.Data=="scale-ok")ScaleSkipped=e.Data=="scale-skipped";
            else if(e.Data=="panel-failed"){PanelFailed=true;SwitchingPanel=false;}
            else if(e.Data=="panel-on" || e.Data=="panel-off"){Output=OutputState.Pending;}
            else if(e.Data=="uu-owner"){UuOwns=true;SawUU=true;}
            else if(e.Data=="vdd-owner")UuOwns=false;
            else if(e.Data!=null && e.Data.StartsWith("grace=")){
                int seconds;
                if(Int32.TryParse(e.Data.Substring(6),out seconds)){
                    DisconnectSeconds=seconds; SawUU=true;
                }
            }
            else if(e.Data!=null && e.Data.StartsWith("layout=")){
                Output=OutputState.Parse(e.Data);SwitchingPanel=false;
            }
            else if(e.Data!=null && !(e.Data=="parent-stop" && Reason!=null) && Reason!="manual")Reason=e.Data;
        };
        Child.Start();
        try{
            Child.BeginOutputReadLine();
            Child.StandardInput.AutoFlush=true;
            Child.StandardInput.WriteLine(reconnect?(Direct?"direct":"reconnect"):test?"test":"idle");
            Child.StandardInput.WriteLine(plan.Key);
            Child.StandardInput.WriteLine(plan.PanelScale);
            Child.StandardInput.WriteLine(plan.VirtualScale);
            if(!test){
                uiPulse=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input);
                uiPulse.Interval=TimeSpan.FromMilliseconds(400);
                uiPulse.Tick+=delegate{if(uiPulse!=null)SendPulse();};
                uiPulse.Start();
            }
        }catch{Stop();throw;}
    }
    internal void Stop(){
        StopPulse();
        Cancelled=true;
        try{Child.StandardInput.Close();}catch(Exception){}
    }
    internal bool Poll(out int code)
    {
        code=RouteWorker.Refused;
        if(activated)Switched=true;
        if(!Child.HasExited){
            if(!Cancelled){
                if(Reconnect && Remaining==0){Reason=Confirmed?"confirmed":"timeout";Stop();}
                else if(!Switched && watch.ElapsedMilliseconds>15000)Stop();
                else try{Child.StandardInput.WriteLine("ping");}catch(Exception){Stop();}
            }
            return false;
        }
        StopPulse();
        Child.WaitForExit();Switched=activated;
        code=Child.ExitCode;
        Child.Dispose();
        if(code==RouteWorker.RecoveryNeeded || (code!=RouteWorker.Success && code!=RouteWorker.Changed &&
          code!=RouteWorker.Refused && code!=RouteWorker.Interrupted && code!=RouteWorker.ScaleUnverified)){
            int recovery=RouteWorker.Restore(new DisplayApi(),Plan);
            if(recovery!=RouteWorker.Success)code=recovery;
        }
        return true;
    }
}
