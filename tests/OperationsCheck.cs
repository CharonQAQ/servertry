using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

// Build a private GUI-less test process, never launch user applications in tests.
class WatchFixture {
    static int Main(string[] args){
        string prefix=System.Windows.Forms.Application.ExecutablePath;
        if(args.Length==0){File.WriteAllText(prefix+".restarted","ok");return 0;}
        for(int n=0;n<150 && !File.Exists(prefix+".release");n++)Thread.Sleep(100);
        return args[0]=="fail"?9:0;
    }
}

class OperationsCheck {
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);Console.WriteLine("PASS "+what);}
    static void Fixture(string path,bool crash,bool restart){
        var events=new List<string>();
        using(var watcher=new TaskWatch(new WatchRule{File=path,Restart=restart},events.Add)){
            watcher.Sample(()=>false);
            Check(events.Count==0,"does not start a missing process");
            using(var p=Process.Start(new ProcessStartInfo(path,crash?"fail":"normal"){UseShellExecute=false,CreateNoWindow=true})){
                try{
                    Thread.Sleep(400);
                    watcher.Sample(()=>false);
                    Check(events.Any(e=>e.Contains("监测")),"identified fixture by path");
                }finally{File.WriteAllText(path+".release","ok");}
                Check(p.WaitForExit(3000),"fixture exited");
            }
            string first=watcher.Sample(()=>false);
            if(crash && restart){
                Check(first.Contains("等待重新启动"),"nonzero exit starts countdown");
                Thread.Sleep(15500);watcher.Sample(()=>false);
                for(int i=0;i<40 && !File.Exists(path+".restarted");i++)Thread.Sleep(100);
                Check(File.Exists(path+".restarted"),"opted-in fixture restarted after 15 seconds");
            }else Check(!first.Contains("等待重新启动") && !File.Exists(path+".restarted"),"normal exit or observe only");
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            var now=DateTime.UtcNow;
            var limit=new RetryWindow();
            Check(!limit.QueueExit(0,true,now) && !limit.QueueExit(9,false,now),"normal exit and monitor-only policy");
            for(int i=0;i<4;i++){
                var t=now.AddMinutes(i);
                Check(limit.QueueExit(9,true,t) && !limit.TryTake(t.AddSeconds(14)) && limit.TryTake(t.AddSeconds(15))==(i<3),"15-minute restart limit "+i);
            }
            limit.QueueExit(9,true,now.AddMinutes(16));
            Check(limit.TryTake(now.AddMinutes(16).AddSeconds(15)),"budget recovered");
            limit.QueueExit(9,true,now);
            Check(!limit.TryTake(now.AddMinutes(2)),"skip stale request after suspend");
            Check(Telemetry.Busy(100,200,50,75)==75 && Telemetry.Busy(0,200,0,1)==-1,"CPU sample delta");
            var history=new MonitorHistory();int count=0;
            history.Notify=message=>count++;
            var prefs=new OperationPrefs{WarnLoad=true,WarnLink=true};
            for(int i=0;i<70;i++)history.Add(new Snapshot{Ram=94,Disk=92,Connected=i<30,Plugged=i<40,Stamp=now.AddSeconds(i)},prefs);
            Check(count==4 && history.Samples.Count==61,"power, network, memory and storage notifications are deduplicated");
            var probe=new Telemetry();probe.Read();Thread.Sleep(250);
            var sample=probe.Read();
            Check(sample.Cpu>=0 && sample.Ram>=0 && sample.Disk>=0 && sample.Uptime!="—","read-only live local host telemetry");
            if(args.Length==3){
                Fixture(args[0],false,true);Fixture(args[1],true,false);Fixture(args[2],true,true);
            }
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}