using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;
using System.Diagnostics;

internal sealed class Snapshot {
    internal int Cpu=-1,Ram=-1,Disk=-1;
    internal string Memory="—",Volumes="—",NetName="未连接",Ip="",Speed="—",Power="未知",Uptime="—";
    internal bool? Plugged,Connected;
    internal DateTime Stamp=DateTime.Now;
    internal static string Percent(int value){return value<0?"—":value+"%";}
    internal static string Duration(TimeSpan t){
        return (t.Days>0?t.Days+" 天 ":"")+t.Hours+" 小时 "+t.Minutes+" 分";
    }
}
internal sealed class Telemetry {
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus {
        internal uint Length,Load;
        internal ulong Total,Free,TotalPage,FreePage,TotalVirtual,FreeVirtual,Extended;
    }
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")]static extern ulong GetTickCount64();
    ulong idle,total;
    long rx,tx,moment;
    string adapter;
    internal static int Busy(ulong previous,ulong now,ulong prevIdle,ulong idleNow){
        if(previous==0 || now<=previous || idleNow<prevIdle || idleNow-prevIdle>now-previous)return -1;
        return (int)Math.Round(100.0*(1.0-(idleNow-prevIdle)/(double)(now-previous)));
    }
    static string GB(double bytes){return (bytes/1073741824d).ToString("0.#")+" GB";}
    static string Rate(double n){return n<1048576?(n/1024).ToString("0")+" KB/s":(n/1048576).ToString("0.0")+" MB/s";}
    void Network(Snapshot s){
        var candidates=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
            n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.NetworkInterfaceType!=NetworkInterfaceType.Tunnel)
            .Select(n=>new{Device=n,Info=n.GetIPProperties()}).OrderByDescending(n=>n.Info.GatewayAddresses.Count>0);
        foreach(var n in candidates){
            var ip=n.Info.UnicastAddresses.FirstOrDefault(a=>a.Address.AddressFamily==AddressFamily.InterNetwork &&
                !a.Address.ToString().StartsWith("169.254."));
            if(ip==null)continue;
            s.Ip=ip.Address.ToString();s.Connected=true;s.NetName=n.Device.Name;
            var stats=n.Device.GetIPv4Statistics();
            long time=Stopwatch.GetTimestamp();
            double span=(time-moment)/(double)Stopwatch.Frequency;
            if(n.Device.Id==adapter && span>0 && stats.BytesReceived>=rx && stats.BytesSent>=tx)
                s.Speed="↓ "+Rate((stats.BytesReceived-rx)/span)+"    ↑ "+Rate((stats.BytesSent-tx)/span);
            rx=stats.BytesReceived;tx=stats.BytesSent;moment=time;adapter=n.Device.Id;
            return;
        }
        adapter=null;s.Connected=false;s.NetName="无可用 IPv4";
    }
    internal Snapshot Read(){
        var s=new Snapshot();
        s.Uptime=Snapshot.Duration(TimeSpan.FromMilliseconds(GetTickCount64()));
        ulong i,k,u;
        if(GetSystemTimes(out i,out k,out u)){s.Cpu=Busy(total,k+u,idle,i);total=k+u;idle=i;}
        var m=new MemoryStatus{Length=(uint)Marshal.SizeOf(typeof(MemoryStatus))};
        if(GlobalMemoryStatusEx(ref m) && m.Total>0){
            s.Ram=(int)m.Load;s.Memory=GB(m.Total-m.Free)+" / "+GB(m.Total)+"  ·  "+s.Ram+"%";
        }
        try{
            string disk=Path.GetPathRoot(Environment.SystemDirectory);
            var volumes=new List<string>();
            foreach(var d in DriveInfo.GetDrives())try{
                if(d.DriveType!=DriveType.Fixed || !d.IsReady || d.TotalSize<=0)continue;
                long all=d.TotalSize,free=d.AvailableFreeSpace;
                int percent=(int)Math.Round((all-free)*100d/all);
                if(String.Equals(d.Name,disk,StringComparison.OrdinalIgnoreCase))s.Disk=percent;
                volumes.Add(d.Name.Substring(0,2)+"    可用 "+GB(free)+" / "+GB(all)+"    ·    已用 "+percent+"%");
            }catch(Exception){}
            if(volumes.Count>0)s.Volumes=String.Join("\n",volumes);
        }catch(Exception){}
        try{
            var p=SystemInformation.PowerStatus;
            if(p.PowerLineStatus!=PowerLineStatus.Unknown){
                s.Plugged=p.PowerLineStatus==PowerLineStatus.Online;
                s.Power=s.Plugged.Value?"外接电源":"电池供电";
            }
            if(p.BatteryChargeStatus!=BatteryChargeStatus.Unknown && (p.BatteryChargeStatus&BatteryChargeStatus.NoSystemBattery)==0 &&
               p.BatteryLifePercent>=0 && p.BatteryLifePercent<=1)s.Power+="  ·  电池 "+Math.Round(p.BatteryLifePercent*100)+"%";
        }catch(Exception){}
        try{Network(s);}catch(Exception){s.NetName="读取失败";}
        return s;
    }
}

internal sealed class MonitorHistory {
    internal readonly List<Snapshot> Samples=new List<Snapshot>();
    internal readonly List<string> Lines=new List<string>();
    internal Snapshot Last {get{return Samples.Count>0?Samples[Samples.Count-1]:null;}}
    internal Action<string> Notify;
    DateTime? heavy;
    bool memWarning,diskWarning;
    internal void Event(string message,bool notify){
        Lines.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"    "+message);
        if(Lines.Count>24)Lines.RemoveAt(24);
        if(notify && Notify!=null)Notify(message);
    }
    internal void Add(Snapshot value,OperationPrefs p){
        var last=Last;
        if(last!=null){
            if(last.Plugged.HasValue && value.Plugged.HasValue && last.Plugged!=value.Plugged)
                Event(value.Plugged.Value?"已连接外接电源":"外接电源已断开",p.WarnLink);
            if(last.Connected.HasValue && value.Connected.HasValue && last.Connected!=value.Connected)
                Event(value.Connected.Value?"本机 IPv4 连接已恢复":"本机 IPv4 连接中断",p.WarnLink);
            if((value.Stamp-last.Stamp).TotalSeconds>30 || value.Stamp<last.Stamp)heavy=null;
        }
        if(value.Ram>=90){
            if(!heavy.HasValue)heavy=value.Stamp;
            if(!memWarning && (value.Stamp-heavy.Value).TotalSeconds>=60){
                memWarning=true;Event("内存使用率持续达到 90%",p.WarnLoad);
            }
        }else {heavy=null;if(value.Ram>=0 && value.Ram<85)memWarning=false;}
        if(value.Disk>90 && !diskWarning){diskWarning=true;Event("系统盘剩余空间低于 10%",p.WarnLoad);}
        if(value.Disk>=0 && value.Disk<88)diskWarning=false;
        Samples.Add(value);
        Samples.RemoveAll(s=>s.Stamp<value.Stamp.AddSeconds(-60) || s.Stamp>value.Stamp);
        if(Samples.Count>65)Samples.RemoveAt(0);
    }
}