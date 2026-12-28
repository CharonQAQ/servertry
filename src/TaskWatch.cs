using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

internal sealed class WatchRule {
    internal string File;
    internal bool Restart;
    internal static bool Accept(string path){
        try{
            return !String.IsNullOrEmpty(path) && path.Length>3 && path[1]==':' && path[2]=='\\' &&
                Path.GetFullPath(path)==path && path.IndexOf(':',2)<0 &&
                Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(path,System.Windows.Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\",StringComparison.OrdinalIgnoreCase) &&
                new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Fixed;
        }catch(Exception){return false;}
    }
}
internal sealed class OperationPrefs {
    const string Key=@"Software\ZhuangSi\Operations";
    internal bool WarnLoad,WarnLink;
    internal readonly List<WatchRule> Rules=new List<WatchRule>();
    internal static OperationPrefs Load(){
        var p=new OperationPrefs();
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(Key)){
                if(key==null)return p;
                p.WarnLoad=Object.Equals(key.GetValue("Resources"),1);
                p.WarnLink=Object.Equals(key.GetValue("Links"),1);
                var lines=key.GetValue("Apps") as string[] ?? new string[0];
                foreach(string line in lines.Take(8)){
                    if(line.Length<4 || !WatchRule.Accept(line.Substring(1)))continue;
                    if(!p.Rules.Any(r=>String.Equals(r.File,line.Substring(1),StringComparison.OrdinalIgnoreCase)))
                        p.Rules.Add(new WatchRule{File=line.Substring(1),Restart=line[0]=='1'});
                }
            }
        }catch(Exception){}
        return p;
    }
    internal void Save(){
        using(var k=Registry.CurrentUser.CreateSubKey(Key)){
            k.SetValue("Resources",WarnLoad?1:0);
            k.SetValue("Links",WarnLink?1:0);
            k.SetValue("Apps",Rules.Select(r=>(r.Restart?"1":"0")+r.File).ToArray(),RegistryValueKind.MultiString);
        }
    }
}
internal sealed class RetryWindow {
    readonly Queue<DateTime> attempts=new Queue<DateTime>();
    internal DateTime? Due;
    internal bool QueueExit(int code,bool enabled,DateTime now){
        Due=enabled && code!=0?(DateTime?)now.AddSeconds(15):null;return Due.HasValue;
    }
    internal bool TryTake(DateTime now){
        if(!Due.HasValue || Due.Value>now)return false;
        DateTime expected=Due.Value;Due=null;
        while(attempts.Count>0 && (now-attempts.Peek()).TotalMinutes>=15)attempts.Dequeue();
        if(attempts.Count>=3 || (now-expected).TotalSeconds>30)return false;
        attempts.Enqueue(now);return true;
    }
}

// Observe one exact executable in this session. Never terminate a process or
// launch a missing program on initial scan. No command strings or elevation.
internal sealed class TaskWatch:IDisposable {
    readonly WatchRule rule;
    readonly RetryWindow retry=new RetryWindow();
    readonly int session;
    readonly Action<string> log;
    Process current;
    DateTime started;
    long originalLength;
    DateTime originalWrite;
    string status="等待程序启动";
    internal TaskWatch(WatchRule config,Action<string> report){
        rule=config;log=report;
        using(var me=Process.GetCurrentProcess())session=me.SessionId;
    }
    void Record(string msg){status=msg;log(Path.GetFileName(rule.File)+" · "+msg);}
    public void Dispose(){
        retry.Due=null;
        if(current!=null)current.Dispose();
        current=null;
    }
    internal string Sample(Func<bool> cancelled){
        if(cancelled())return status;
        try{
            if(current!=null && current.HasExited){
                int code=current.ExitCode;
                current.Dispose();current=null;
                bool queued=retry.QueueExit(code,rule.Restart,DateTime.UtcNow);
                Record(code==0?"正常退出":queued?"非零退出，等待重新启动":"退出码 "+code);
            }
            if(current==null){
                Process one=null;int matches=0;bool unknown=false;
                foreach(var app in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(rule.File))){
                    try{
                        if(app.SessionId==session && String.Equals(app.MainModule.FileName,rule.File,StringComparison.OrdinalIgnoreCase)){
                            matches++;
                            if(matches==1){one=app;continue;}
                        }
                    }catch(Exception){unknown=true;}
                    app.Dispose();
                }
                if(matches>1 || unknown){
                    if(one!=null)one.Dispose();
                    retry.Due=null;
                    return status=matches>1?"多个实例 · 暂停守护":"无法确认进程 · 暂停守护";
                }
                if(one!=null){
                    current=one;retry.Due=null;
                    // Hold a handle so ExitCode remains available after termination.
                    if(current.Handle==IntPtr.Zero)throw new InvalidOperationException();
                    started=current.StartTime;
                    var file=new FileInfo(rule.File);originalLength=file.Length;originalWrite=file.LastWriteTimeUtc;
                    Record("已开始监测");
                }else if(retry.Due.HasValue){
                    var now=DateTime.UtcNow;
                    if(now<retry.Due.Value)return "等待重新启动 · "+Math.Ceiling((retry.Due.Value-now).TotalSeconds)+" 秒";
                    if(!retry.TryTake(now)){Record("已停止重试，检查后请手动启动");return status;}
                    var file=new FileInfo(rule.File);
                    if(!file.Exists || file.Length!=originalLength || file.LastWriteTimeUtc!=originalWrite || !WatchRule.Accept(rule.File)){
                        Record("文件已变化，已取消重新启动");return status;
                    }
                    var info=new ProcessStartInfo(rule.File){UseShellExecute=false,WorkingDirectory=file.DirectoryName};
                    if(!cancelled()){
                        using(var launched=Process.Start(info)){Record("已请求重新启动");}
                    }
                }else if(!File.Exists(rule.File))return "找不到程序文件";
            }
            if(current!=null){
                var elapsed=DateTime.Now-started;
                status=(current.MainWindowHandle!=IntPtr.Zero && !current.Responding?"无响应":"运行中")+" · "+Snapshot.Duration(elapsed);
            }
        }catch(Exception){
            Dispose();Record("操作失败，等待手动启动");
        }
        return status;
    }
}