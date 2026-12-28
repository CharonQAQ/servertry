using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

internal sealed partial class TrayApp {
    readonly MonitorHistory health=new MonitorHistory();
    readonly Telemetry telemetry=new Telemetry();
    readonly Dictionary<string,string> watchStatus=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly object watchLock=new object();
    volatile OperationPrefs ops=OperationPrefs.Load();
    volatile bool ending;
    OperationPrefs watchingPrefs;
    readonly List<TaskWatch> watches=new List<TaskWatch>();
    int sampling,checking;
    void Ending(object sender,SessionEndingEventArgs args){ending=true;}
    void BeginOperations(){
        SystemEvents.SessionEnding+=Ending;
        health.Notify=text=>tray.ShowBalloonTip(5000,"servertry",text, System.Windows.Forms.ToolTipIcon.Info);
        health.Event("servertry 已启动",false);
        Collect();
    }
    void EndOperations(){
        ending=true;
        SystemEvents.SessionEnding-=Ending;
        if(Monitor.TryEnter(watchLock)){
            try{foreach(var item in watches)item.Dispose();}finally{Monitor.Exit(watchLock);}
        }
    }
    void ReloadOperations(){
        ops=OperationPrefs.Load();
        watchStatus.Clear();
    }
    void Collect(){
        if(ending || stopping || Interlocked.Exchange(ref sampling,1)!=0)return;
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                var s=telemetry.Read();
                Post(delegate{health.Add(s,ops);ShowOperations();});
            }catch(Exception){}
            finally{Interlocked.Exchange(ref sampling,0);}
        });
    }
    void ShowOperations(){
        if(options!=null)options.Present(health,watchStatus,guarded?"按会话或进程避让":remote.Active?"检测到 UU 防窥":"未触发");
    }
    void PollOperations(){
        if(ending || stopping)return;
        if(options!=null && ticks%2==0)options.PollTheme();
        if(ticks%(options!=null && cover==null?2:10)==0 || ticks==1)Collect();
        if(ticks%3!=0 || Interlocked.Exchange(ref checking,1)!=0)return;
        var pref=ops;
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                lock(watchLock){
                    Func<bool> cancelled=()=>ending||stopping||pref!=ops||Environment.HasShutdownStarted;
                    if(cancelled())return;
                    if(pref!=watchingPrefs){
                        foreach(var old in watches)old.Dispose();
                        watches.Clear();watchingPrefs=pref;
                        foreach(var rule in pref.Rules)
                            watches.Add(new TaskWatch(rule,msg=>Post(delegate{health.Event(msg,false);})));
                    }
                    var results=watches.Select(w=>w.Sample(cancelled)).ToArray();
                    if(!cancelled() && results.Length>0)Post(delegate{
                        if(pref!=ops)return;
                        for(int i=0;i<results.Length;i++)watchStatus[pref.Rules[i].File]=results[i];
                        ShowOperations();
                    });
                    if(ending)foreach(var item in watches)item.Dispose();
                }
            }catch(Exception){}
            finally{Interlocked.Exchange(ref checking,0);}
        });
    }
}