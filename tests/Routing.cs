using System;
using System.Diagnostics;
using System.Threading;
using System.Linq;
class FakeApi : DisplayApi
{
    internal bool remote,noDriver,failValidation,fail1,fail2,fail3,deny,ignoreChange;
    internal int writes,saves;
    internal int panelScale=200,virtualScale=100,scaleWrites;
    internal bool ignoreScale;
    internal override int Scale(DisplayMap map){return map.PanelOnly?panelScale:map.OnlyVdd?virtualScale:0;}
    internal override bool SetScale(DisplayMap map,int percent){
        if(remote || !map.SameSnapshot(current) || !(map.PanelOnly || map.OnlyVdd))throw new Exception("unsafe scale target");
        scaleWrites++;
        if(!ignoreScale){
            if(map.PanelOnly)panelScale=percent;
            else virtualScale=percent;
        }
        return true;
    }
    internal override int SavePanel(DisplayMap panel){
        if(!panel.PanelOnly || !panel.PanelMatches(current) || remote)return 87;
        saves++;return 0;
    }
    public static DisplayMap ClonePanel(){
        var c=new DisplayMap{Paths=new byte[144],Modes=new byte[192],Keys=new[]{"内屏1","VDD1"},
            Kinds=new[]{"内屏","VDD"},Names=new[]{"内屏","VDD"}};
        Array.Copy(Map("内屏").Modes,0,c.Modes,64,64);
        DisplayMap.Put(c.Modes,0,2);DisplayMap.Put(c.Modes,128,2);
        for(int i=0;i<2;i++){
            int pos=i*72;
            DisplayMap.Put(c.Paths,pos+12,1);DisplayMap.Put(c.Paths,pos+32,(uint)(i*2));
            DisplayMap.Put(c.Paths,pos+48,(uint)(i==0?165:60));DisplayMap.Put(c.Paths,pos+52,1);
            DisplayMap.Put(c.Paths,pos+68,1);
        }
        return c;
    }
    internal DisplayMap current=Map("内屏");
    public static DisplayMap Map(string kind){
        var m=new DisplayMap{Paths=new byte[72],Modes=new byte[64],Keys=new[]{kind+"1"},Kinds=new[]{kind},Names=new[]{kind}};
        DisplayMap.Put(m.Modes,0,1);DisplayMap.Put(m.Modes,16,3200);DisplayMap.Put(m.Modes,20,2000);
        DisplayMap.Put(m.Paths,60,1);DisplayMap.Put(m.Paths,68,1);return m;
    }
    public static DisplayMap Triple(){
        var a=ClonePanel();
        Array.Resize(ref a.Paths,216);Array.Resize(ref a.Modes,320);
        a.Kinds=new[]{"内屏","VDD","UU"};a.Names=a.Kinds;a.Keys=new[]{"内屏1","VDD1","UU1"};
        DisplayMap.Put(a.Paths,156,3);DisplayMap.Put(a.Paths,176,4);DisplayMap.Put(a.Paths,212,1);
        Array.Copy(Map("UU").Modes,0,a.Modes,192,64);
        DisplayMap.Put(a.Modes,220,3200);DisplayMap.Put(a.Modes,256,2);
        return a;
    }
    readonly Stopwatch simulation=Stopwatch.StartNew();
    bool joined,left;
    internal override DisplayMap Query(bool all){
        if(Environment.GetEnvironmentVariable("SIMULATE_LOOP_50")=="yes" && !all){
            var t=simulation.ElapsedMilliseconds;
            if(t>=800 && t<21000){
                var cycle=t%7000;
                if(cycle>=1000 && cycle<3800){remote=true;current=Triple();}
                else if(remote){remote=false;current=Map("VDD");}
            }
        }
        if(Environment.GetEnvironmentVariable("SIMULATE_UU_46")=="yes" && !all){
            if(!joined && simulation.ElapsedMilliseconds>600){joined=remote=true;current=Triple();}
            if(joined && !left && simulation.ElapsedMilliseconds>16000){left=true;remote=false;current=ClonePanel();}
        }
        return all&&!noDriver?Map("VDD"):current;
    }
    internal override bool UuSignal(){return remote;}
    internal override bool Blocked(){return remote;}
    internal override int Config(DisplayMap map,bool apply,bool flexible){
        if(!apply)return failValidation?87:0;
        ++writes;
        if(map.OnlyVdd && deny)return 87;
        if(map.Physical && ((writes==2 && fail1)||(writes==3 && fail2)|| (writes==4&&fail3)))return 87;
        // An actual query after an emergency panel-only apply returns a resolved mode.
        if(map.VirtualClone && !ignoreChange){
            current=ClonePanel();
            return 0;
        }
        if(!ignoreChange)current=map.Physical && map.Modes.Length==0 ? Map("内屏") : map;
        return 0;
    }
}
class Tests {
    static void Check(bool b,string name){if(!b)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Scales(){
        int offset;
        var panel=new ScaleRange(-4,-2,3,144);
        Check(panel.Current==150 && panel.Offset(200,out offset) && offset==0 &&
            panel.Offset(100,out offset) && offset==-4 && !panel.Offset(350,out offset),"native panel step range");
        Check(new ScaleRange(-1,0,2,120).Offset(175,out offset) && offset==2 &&
            new ScaleRange(-4,-2,3,192).Current==0 && new ScaleRange(-4,0,3,153).Current==0 &&
            new ScaleRange(Int32.MinValue,0,3,96).Current==0,"different recommendations and conflicting data");
        var api=new FakeApi();
        var plan=DisplayPlan.Inspect(api);
        Check(plan.PanelScale==200 && plan.Summary.Contains("200%") && api.scaleWrites==0,"snapshot is read only");
        plan.VirtualScale=150;
        int result=RouteWorker.Execute(api,plan,delegate{
            if(!api.current.OnlyVdd || api.virtualScale!=150 || api.panelScale!=200)return 12;
            api.panelScale=150;
            return RouteWorker.Interrupted;
        });
        Check(result==15 && api.current.PanelOnly && api.panelScale==200 && api.virtualScale==150 && api.scaleWrites==2,
            "hotkey interruption restores 200% independently from 150% virtual");
        Check(RouteWorker.Restore(api,plan)==0 && api.scaleWrites==2,"matching scale avoids writes");
        api.panelScale=175;
        Check(RouteWorker.Execute(api,plan,()=>0)==11 && api.scaleWrites==2,"cancel stale snapshot");
        plan=DisplayPlan.Inspect(api);
        api.panelScale=100;
        Check(RouteWorker.FollowRelease(api,plan,out result) && result==0 && api.panelScale==175,
            "deferred UU release restores user choice, not a constant");
        api.panelScale=150;api.ignoreScale=true;
        Check(RouteWorker.Restore(api,plan)==RouteWorker.ScaleUnverified && api.scaleWrites==4,"ineffective write warns without retries");
        api.remote=true;
        Check(RouteWorker.Restore(api,plan)==RouteWorker.ScaleUnverified && api.scaleWrites==4,"avoid remote owner");
        api=new FakeApi{panelScale=0};
        plan=DisplayPlan.Inspect(api);plan.VirtualScale=150;
        Check(RouteWorker.Execute(api,plan,()=>0)==0 && api.scaleWrites==0,"unknown DPI skips both scale writes");
        api=new FakeApi();
        plan=DisplayPlan.Inspect(api);
        Check(RouteWorker.Execute(api,plan,()=>0)==0 && api.scaleWrites==0,"default retains virtual preference");
        plan.VirtualScale=125;
        api.current=FakeApi.Triple();
        Check(!RouteScale.Apply(api,plan,false) && !RouteScale.Apply(api,plan,true) && api.scaleWrites==0,"reject mixed display paths");
    }
    static int Main(string[] args){
        try{
        if(args.Length>0 && args[0]=="--display-worker")return RouteWorker.Run();
        Scales();

        var vdd=FakeApi.Map("VDD"); vdd.Keys[0]=@"ROOT\DISPLAY\0000:83886336:VDD";
        var hybrid=new DisplayPlan{Original=FakeApi.Map("内屏"),Target=vdd};
        var standalone=FakeApi.Map("VDD");standalone.Keys[0]=@"ROOT\DISPLAY\0000:256:VDD";
        Check(hybrid.IsTarget(standalone),"same driver instance moves to standalone output");
        standalone.Keys[0]=@"ROOT\DISPLAY\0001:256:VDD";
        Check(!hybrid.IsTarget(standalone) && !hybrid.IsTarget(FakeApi.Map("UU")) && !hybrid.IsTarget(FakeApi.Map("内屏")),"different adapter, UU and panel rejected");
        var api=new FakeApi();
        var clone=FakeApi.ClonePanel();
        api.current=clone;
        Check(clone.PanelClone && !DisplayPlan.Inspect(api).Ready,"clone is not a server return path");
        var local=NormalDisplay.Check(api,clone);
        Check(local.PanelOnly && local.DesktopSize(0)=="3200 × 2000" && DisplayMap.Read(local.Paths,48)==165 &&
          DisplayMap.Read(local.Paths,12)==0 && DisplayMap.Read(local.Paths,32)==1 && api.writes==0,"preserve mode, refresh and compact indices");
        api.remote=true;
        try{NormalDisplay.Separate(api,clone,true);}catch(InvalidOperationException){}
        Check(api.writes==0 && api.saves==0,"block remote separation");
        api.remote=false;
        var extended=FakeApi.ClonePanel();DisplayMap.Put(extended.Paths,80,3);api.current=extended;
        try{NormalDisplay.Separate(api,clone,true);}catch(InvalidOperationException){}
        Check(!extended.PanelClone && api.writes==0,"no change to extended desktop");
        api.current=clone;
        NormalDisplay.Separate(api,clone,true);
        var normal=DisplayPlan.Inspect(api);
        Check(api.saves==1 && api.writes==1 && normal.Ready && normal.Original.PanelOnly,"persist panel-only, independent VDD remains available");
        Check(RouteWorker.Execute(api,normal,()=>api.current.OnlyVdd?0:11)==0 && api.current.PanelOnly && api.saves==1,"temporary server route returns to panel only");
        int restored;
        api.current=FakeApi.ClonePanel();
        Check(RouteWorker.FollowRelease(api,normal,out restored) && restored==0 && api.current.PanelOnly,"UU released into clone returns to panel only");
        api.current=FakeApi.ClonePanel();api.current.Keys[1]="VDD2";
        int prior=api.writes;
        Check(RouteWorker.FollowRelease(api,normal,out restored) && restored==13 && api.writes==prior,"do not modify a different clone");
        api.current=FakeApi.ClonePanel();api.current.Kinds[1]="UU";
        Check(!RouteWorker.FollowRelease(api,normal,out restored) && api.writes==prior,"UU ownership protected");
        api=new FakeApi();
        var p=DisplayPlan.Inspect(api);
        Check(!p.AutomaticMode && p.Target.DesktopSize(0)=="3200 × 2000","native VDD mode prepared");
        var timer=new ReconnectClock();
        Check(timer.Sample(90000,false)==-1 && timer.Sample(91000,true)==-1 && timer.Sample(92000,false)==15
            && timer.Sample(106999,false)==1 && timer.Sample(107000,true)==-1 && timer.Sample(108000,false)==15
            && timer.Sample(123000,false)==0,"15s starts only after UU, reconnect cancels");
        var three=FakeApi.Triple();
        var good=OutputState.From(p,FakeApi.Map("VDD"));
        var mixed=OutputState.From(p,three);
        var warn=new RouteAlert();
        Check(good.Kind=="solo" && !good.Warning && good.Detail.Contains("3200 × 2000"),"actual single VDD snapshot");
        Check(OutputState.Parse(mixed.Wire()).Kind=="uu-panel" && OutputState.Parse(mixed.Wire()).Detail==mixed.Detail,"pipe transports conflict and sizes");
        Check(!warn.Sample(mixed) && warn.Sample(mixed) && !warn.Sample(mixed),"single notice after sustained problem");
        warn.Sample(good);Check(!warn.Sample(mixed),"transient recovery does not spam");
        warn.Sample(good);warn.Sample(good);warn.Sample(good);
        Check(!warn.Sample(mixed) && warn.Sample(mixed),"alert resets after stable recovery");
        var resized=FakeApi.Map("VDD");DisplayMap.Put(resized.Modes,16,1920);
        Check(OutputState.From(p,resized).Kind=="size" && OutputState.From(p,resized).Detail.Contains("1920"),"resolution warning");
        Check(OutputState.From(p,FakeApi.Map("UU")).Kind=="uu" && OutputState.From(p,FakeApi.Map("内屏")).Kind=="panel","UU and panel distinct");
        Check(OutputState.Parse("layout=uu|bad!").Warning && OutputState.From(p,null).Warning,"invalid and unknown state safe");
        var foreign=new FakeApi{current=FakeApi.Map("VDD")};foreign.current.Keys[0]="DifferentVDD";
        Check(RouteWorker.Restore(foreign,p)==13 && foreign.writes==0,"foreign VDD not overwritten");
        var hz=FakeApi.Map("内屏");var changed=FakeApi.Map("内屏");
        DisplayMap.Put(hz.Paths,48,165);DisplayMap.Put(hz.Paths,52,1);
        DisplayMap.Put(changed.Paths,48,60);DisplayMap.Put(changed.Paths,52,1);
        Check(!hz.Restored(changed) && hz.Restored(hz),"detect refresh-rate drift even at unchanged size");
        var drift=new FakeApi{current=changed};
        Check(RouteWorker.Restore(drift,new DisplayPlan{Original=hz,Target=p.Target})==0 && drift.writes==1 && hz.Restored(drift.current),"repair original timing");
        Check(RouteWorker.DirectLimitMs==90000 && RouteWorker.ClickGraceMs==15000,"independent direct test deadlines");
        Check(p.Ready && p.Target.OnlyVdd && api.writes==0,"preflight has no changes");
        Check(DisplayApi.Kind("ROOT",new[]{@"Root\MttVDD"},5)=="VDD","match actual MttVDD INF");
        Check(DisplayApi.Kind("ROOT",new[]{@"Root\GameViewerIddDriver"},5)=="UU","UU separate from VDD");
        Check(DisplayApi.Kind("ROOT",new[]{"other"},17)=="其他","reject unknown driver");
        api.remote=true;
        Check(!DisplayPlan.Inspect(api).Ready && RouteWorker.Execute(api,p,()=>0)==11 && api.writes==0,"refuse remote preflight and recheck");
        api.remote=false;api.noDriver=true;
        Check(!DisplayPlan.Inspect(api).Ready,"no driver");
        api.noDriver=false;api.failValidation=true;Check(!DisplayPlan.Inspect(api).Ready,"blocked on validation");
        api.failValidation=false;api.deny=true;Check(RouteWorker.Execute(api,p,()=>0)==12 && api.current.Physical,"failed apply");
        api=new FakeApi();
        Check(RouteWorker.Execute(api,p,()=>api.current.OnlyVdd?0:99)==0 && api.writes==2 && api.current.Physical,"normal switch and rollback");
        api=new FakeApi();
        Check(RouteWorker.Execute(api,p,delegate{throw new Exception("simulated parent failure");})==12 && api.current.Physical,"rollback on exception");
        api=new FakeApi{fail1=true,fail2=true};
        Check(RouteWorker.Execute(api,p,()=>0)==0 && api.writes==4 && api.current.Physical,"emergency panel fallback");
        api=new FakeApi{fail1=true,fail2=true,fail3=true};
        Check(RouteWorker.Execute(api,p,()=>0)==14,"failed recovery reported");
        api=new FakeApi();
        Check(RouteWorker.Execute(api,p,delegate{api.current=FakeApi.Map("UU");return 13;})==13 && api.writes==1,"do not overwrite external UU takeover");
        api=new FakeApi();

        api=new FakeApi();int status;
        api.current=FakeApi.Map("UU");
        Check(!RouteWorker.FollowRelease(api,p,out status) && api.writes==0,"hold while UU owns desktop");
        api.current=FakeApi.Map("VDD");api.remote=true;
        Check(!RouteWorker.FollowRelease(api,p,out status) && api.writes==0,"hold while remote signal active");
        api.remote=false;
        Check(RouteWorker.FollowRelease(api,p,out status) && api.writes==1 && api.current.Physical && status==0,"UU released back to test VDD, restored");
        api.current=FakeApi.Map("实体屏");
        Check(RouteWorker.FollowRelease(api,p,out status) && status==13 && api.writes==1,"preserves unrelated display after release");
        var smaller=FakeApi.Map("内屏");
        DisplayMap.Put(smaller.Modes,16,1920);DisplayMap.Put(smaller.Modes,20,1080);
        api=new FakeApi{current=smaller};
        Check(!p.Original.SameDesktop(smaller) && p.Original.Layout==smaller.Layout,"same device, different desktop size");
        Check(RouteWorker.FollowRelease(api,p,out status) && status==0 && api.writes==1 &&
          api.current.DesktopSize(0)=="3200 × 2000","restore resolution when UU releases the same panel at 1920x1080");
        Check(RouteWorker.Restore(api,p)==0 && api.writes==1,"no write when resolution already correct");
        api=new FakeApi{current=smaller,remote=true};
        Check(!RouteWorker.FollowRelease(api,p,out status) && api.writes==0,"do not resize during remote control");
        api.remote=false;
        Check(RouteWorker.Restore(api,p)==0 && api.writes==1 && api.current.DesktopSize(0)=="3200 × 2000","normal server exit repairs mode");
        api=new FakeApi{current=smaller,failValidation=true};
        Check(RouteWorker.FollowRelease(api,p,out status) && status==13 && api.writes==0,"reject invalid restoration");
        api=new FakeApi{current=smaller,ignoreChange=true};
        Check(RouteWorker.FollowRelease(api,p,out status) && status==13 && api.writes==1,"do not claim restoration on ineffective apply");
        api=new FakeApi();
        DisplayMap.Put(api.current.Paths,12,uint.MaxValue);
        Check(!DisplayPlan.Inspect(api).Ready,"block missing source mode");
        api=new FakeApi();
        var session=new RouteSession(DisplayPlan.Inspect(api),true);
        var sw=Stopwatch.StartNew();int code;
        while(!session.Poll(out code)){Thread.Sleep(180);if(sw.ElapsedMilliseconds>16000)throw new Exception("timeout");}
        Check(code==0 && session.Switched && sw.ElapsedMilliseconds>9800,"worker pipe with timer / 10 second rollback");
        session=new RouteSession(DisplayPlan.Inspect(api),true);
        sw.Restart();
        while(!session.Poll(out code)){
            if(session.Switched) session.Stop();
            Thread.Sleep(180);
            if(sw.ElapsedMilliseconds>4000)throw new Exception("timeout");
        }
        Check(code==15 && session.Switched,"signal loss rollback on pipe closure");
        Environment.SetEnvironmentVariable("SIMULATE_UU_46","yes");
        var legacy=new RouteSession(p,false,true);
        Environment.SetEnvironmentVariable("SIMULATE_UU_46",null);
        Environment.SetEnvironmentVariable("SIMULATE_LOOP_50","yes");
        var loop=new RouteSession(p,false);
        Environment.SetEnvironmentVariable("SIMULATE_LOOP_50",null);
        var test=new RouteSession(p,false,true,true);
        var noClick=new RouteSession(p,false,true,true);
        var hang=new RouteSession(p,false);
        sw.Restart();
        bool grace=false,clicked=false,ended=false,legacyDone=false,loopDone=false,hangDone=false,sawConflict=false;
        int joins=0,leaves=0;
        bool last=false;long at=0;
        while(true){
            if(!hangDone && sw.ElapsedMilliseconds>7500){
                Check(hang.Poll(out code) && code==15 && hang.Reason=="heartbeat-timeout","unresponsive UI exits after heartbeat timeout");
                hangDone=true;
            }
            if(!legacyDone){
                if(legacy.DisconnectSeconds>0)grace=true;
                if(legacy.Output.Kind=="uu-panel")sawConflict=true;
                if(legacy.Poll(out code)){
                    Check(code==0 && grace && sawConflict && legacy.SawUU && legacy.Reason=="disconnected" && sw.ElapsedMilliseconds>=31000,"legacy release after UU conflict and 15s grace");
                    legacyDone=true;
                }
            }
            if(!loopDone){
                if(loop.UuOwns!=last){last=loop.UuOwns;if(last)joins++;else leaves++;}
                if(sw.ElapsedMilliseconds>22500 && !loop.Cancelled){loop.Reason="manual";loop.Stop();}
                if(loop.Poll(out code)){
                    Check(code==15 && loop.Reason=="manual" && joins==3 && leaves==3 && loop.Output.Kind=="solo","three reconnects do not end unlimited server / hotkey exit");
                    loopDone=true;
                }
            }
            if(!ended){
                if(test.Poll(out code)){
                    Check(clicked && test.Reason=="confirmed" && sw.ElapsedMilliseconds-at>=14900 && (code==0 || code==15),"direct click ends test after 15s");
                    ended=true;
                }else if(!clicked && test.Output.Kind=="solo"){
                    Check(!test.ConfirmDirect(new FakeApi{current=three}) && !test.ConfirmDirect(new FakeApi{current=FakeApi.Map("VDD"),remote=true}),"reject latest conflicting display on click");
                    clicked=test.ConfirmDirect(new FakeApi{current=FakeApi.Map("VDD")});at=sw.ElapsedMilliseconds;
                    Check(clicked && !test.ConfirmDirect(new FakeApi{current=FakeApi.Map("VDD")}) && test.Remaining<=15,"direct confirmation is one-shot");
                }
            }
            if(noClick.Poll(out code)){
                Check(noClick.Reason=="timeout" && sw.ElapsedMilliseconds>=89900 && !noClick.Confirmed,"unconfirmed direct test restores at 90s");break;
            }
            if(sw.ElapsedMilliseconds>95000)throw new Exception("deadline overrun");
            Thread.Sleep(120);
        }
        Check(legacyDone && loopDone && ended && hangDone,"all watchdogs finished");
        return 0;
        }catch(Exception e){Console.WriteLine(e.ToString());return 1;}
    }
}
