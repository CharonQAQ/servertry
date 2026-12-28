using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Diagnostics;

// Serialized device IO, independent of the display watchdog. No write on a scan.
// Requests for the same control supersede stale intermediate slider positions.
internal sealed class LightService {
    internal LightOptions Options=LightOptions.Load();
    internal Action<List<Lamp>,DisplayMap,string> Changed;
    internal Action<string> Failure;
    readonly Action<Action> post;
    readonly Func<DisplayMap> query;
    readonly Func<LightOptions,DisplayMap,List<Lamp>> read;
    readonly object gate=new object();
    sealed class Request {
        internal string Id;
        internal int Value;
        internal bool Contrast,Relative;
    }
    readonly Dictionary<string,Request> pending=new Dictionary<string,Request>();
    bool active,refresh;
    volatile int revision;
    volatile bool closed;
    bool wasDay;
    internal LightService(Action<Action> publish):this(publish,()=>new DisplayApi().Query(false),Lights.Read){}
    internal LightService(Action<Action> publish,Func<DisplayMap> current,Func<LightOptions,DisplayMap,List<Lamp>> enumerate){
        query=current;read=enumerate;
        post=publish;wasDay=Options.Daytime(Minute());
    }
    static int Minute(){var now=DateTime.Now;return now.Hour*60+now.Minute;}
    internal void Configure(LightOptions options){
        lock(gate){
            pending.Clear();revision++;Options=options;wasDay=options.Daytime(Minute());
            refresh=true;Begin();
        }
    }
    internal void CheckClock(bool allowed){CheckClock(allowed,Minute());}
    internal void CheckClock(bool allowed,int minute){
        bool now=Options.Daytime(minute);
        if(Options.Schedule && wasDay!=now && allowed)Set(null,now?Options.DayValue:Options.NightValue,false,false);
        wasDay=now;
    }
    internal void Refresh(){lock(gate){if(!active){refresh=true;Begin();}}}
    internal void Set(string id,int value,bool contrast,bool relative){
        lock(gate){
            string key=(id??"*")+(contrast?":C":":B");
            Request old;
            if(id==null && !contrast && !relative){
                foreach(var k in pending.Keys.Where(k=>k.EndsWith(":B")).ToArray())pending.Remove(k);
            }
            if(relative && pending.TryGetValue(key,out old)){
                value+=old.Value;relative=old.Relative;
            }
            pending[key]=new Request{Id=id,Value=value,Contrast=contrast,Relative=relative};
            revision++;Begin();
        }
    }
    void Begin(){
        if(active||closed)return;
        active=true;ThreadPool.QueueUserWorkItem(delegate{Work();});
    }
    void Work(){
        for(;;){
            List<Request> writes;int serial;LightOptions config;
            lock(gate){
                if(closed || (!refresh && pending.Count==0)){active=false;return;}
                serial=revision;
            }
            Thread.Sleep(170);
            lock(gate){
                if(serial!=revision)continue;
                config=Options;writes=pending.Values.ToList();pending.Clear();refresh=false;
            }
            var lamps=new List<Lamp>();DisplayMap layout=null;string error="";
            try{
                layout=query();
                lamps=read(config,layout);
                if(writes.Count!=0){
                    var expected=new Dictionary<string,int>();
                    foreach(var req in writes){
                        var targets=lamps.Where(l=>req.Id==null || req.Id==l.Id).ToArray();
                        if(targets.Length==0)error="没有可调节的实体屏幕";
                        foreach(var lamp in targets){
                            if(closed)return;
                            if(config!=Options)break;
                            if(query().Layout!=layout.Layout)throw new InvalidOperationException();
                            int v=LightOptions.Percent(req.Relative?lamp.Value+req.Value:req.Value);
                            try{
                                lamp.Set(v,req.Contrast);
                                expected[lamp.Id+(req.Contrast?":C":":B")]=v;
                                if(!req.Contrast)lamp.Value=v;
                            }catch(Exception){error="调节失败，请检查屏幕连接或刷新。";}
                        }
                    }
                    Thread.Sleep(480);
                    layout=query();lamps=read(config,layout);
                    foreach(var e in expected){
                        var found=lamps.FirstOrDefault(l=>l.Id==e.Key.Substring(0,e.Key.Length-2));
                        if(found==null || Math.Abs((e.Key.EndsWith(":C")?found.Contrast:found.Value)-e.Value)>2)
                            error="屏幕读数与目标不同，请刷新核对或检查调光设置。";
                    }
                }
            }catch(Exception){error="暂时无法读取显示器，请稍后刷新。";}
            if(!closed)post(delegate{
                if(closed || serial!=revision)return;
                if(Changed!=null)Changed(lamps,layout,error);
                if(error!="" && writes.Count>0 && Failure!=null)Failure(error);
            });
        }
    }
    internal void Close(){closed=true;}
}

internal static class RemoteRules {
    internal static bool Running(string apps){
        if(String.IsNullOrWhiteSpace(apps))return false;
        foreach(string name in LightOptions.Names(apps)){
            try{
                var all=Process.GetProcessesByName(name);
                bool found=all.Length>0;
                foreach(var p in all)p.Dispose();
                if(found)return true;
            }catch(Exception){continue;}
        }
        return false;
    }
}
