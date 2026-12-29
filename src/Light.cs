using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal sealed class LightOptions {
    internal bool Link, Hotkeys, Schedule, Ddc, Native, BlockRdp=true;
    internal int Day=480,Night=1200,DayValue=85,NightValue=25;
    internal string Apps="";
    const string Key=@"Software\ZhuangSi\Light";
    internal static int Percent(int n){return Math.Max(0,Math.Min(n,100));}
    internal static int Time(string text){
        TimeSpan t;
        return TimeSpan.TryParseExact(text.Trim(),new[]{@"h\:mm",@"hh\:mm"},System.Globalization.CultureInfo.InvariantCulture,out t)
            && t.TotalMinutes<1440?(int)t.TotalMinutes:-1;
    }
    internal static string Clock(int minute){return (minute/60).ToString("00")+":"+(minute%60).ToString("00");}
    internal bool Daytime(int now){return Day<Night?now>=Day&&now<Night:now>=Day||now<Night;}
    internal static string[] Names(string list){
        return list.Split(new[]{',','，',';','；'},StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>Regex.Replace(x.Trim(),@"(?i)\.exe$","")).Where(x=>x!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static LightOptions Load(){
        var p=new LightOptions();
        using(var k=Registry.CurrentUser.OpenSubKey(Key)){
            if(k==null)return p;
            Func<string,int,int> get=(name,fallback)=>{var v=k.GetValue(name);return v is int?(int)v:fallback;};
            p.Link=get("Link",0)==1;p.Hotkeys=get("Hotkeys",0)==1;
            p.Schedule=get("Schedule",0)==1;p.Ddc=get("DDC",0)==1;p.Native=get("Native",0)==1;
            p.BlockRdp=get("BlockRdp",1)==1;
            p.Day=get("Day",480);p.Night=get("Night",1200);
            if(p.Day<0 || p.Night<0 || p.Day>=1440 || p.Night>=1440 || p.Day==p.Night){p.Schedule=false;p.Day=480;p.Night=1200;}
            p.DayValue=Percent(get("DayValue",85));p.NightValue=Percent(get("NightValue",25));
            p.Apps=k.GetValue("Apps") as string??"";
        }
        return p;
    }
    internal void Save(){
        using(var k=Registry.CurrentUser.CreateSubKey(Key)){
            k.SetValue("Link",Link?1:0);k.SetValue("Hotkeys",Hotkeys?1:0);
            k.SetValue("Schedule",Schedule?1:0);k.SetValue("DDC",Ddc?1:0);
            k.SetValue("BlockRdp",BlockRdp?1:0);k.SetValue("Native",Native?1:0);
            k.SetValue("Day",Day);k.SetValue("Night",Night);
            k.SetValue("DayValue",DayValue);k.SetValue("NightValue",NightValue);
            k.SetValue("Apps",Apps);
        }
    }
}

internal sealed class Lamp {
    internal string Id,Name,Driver;
    internal bool BuiltIn;
    internal int Value, Contrast=-1;
    internal Action<int,bool> Write;
    internal void Set(int value,bool contrast){
        if(contrast && Contrast<0)throw new InvalidOperationException();
        Write(LightOptions.Percent(value),contrast);
    }
}

internal static class Lights {
    static string Twinkle(){
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\twinkle-tray\Twinkle Tray.exe");
        if(!File.Exists(path))return null;
        bool found=false;
        foreach(var p in Process.GetProcessesByName("Twinkle Tray")){
            using(p)try{if(String.Equals(p.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))found=true;}catch(Exception){}
        }
        return found?path:null;
    }
    static string Call(string path,string args){
        var info=new ProcessStartInfo(path,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
            StandardOutputEncoding=Encoding.UTF8,WindowStyle=ProcessWindowStyle.Hidden};
        using(var p=Process.Start(info)){
            var output=p.StandardOutput.ReadToEndAsync();
            if(!p.WaitForExit(4200) || p.ExitCode!=0 || !output.Wait(800))throw new IOException("Twinkle Tray 未响应");
            return output.Result;
        }
    }
    internal static IEnumerable<Lamp> ParseTwinkle(string data){
        data=Regex.Replace(data,@"\x1B\[[0-9;]*m","");
        foreach(string group in Regex.Split(data,@"(?im)^\s*MonitorNum\s*:")){
            Func<string,string> field=n=>Regex.Match(group,@"(?im)^[ \t]*"+n+@":[ \t]*(.*)$").Groups[1].Value.Trim();
            string id=field("MonitorID"),type=field("Type").ToLowerInvariant(),name=field("Name");
            int value;
            if(!Regex.IsMatch(id,@"^[a-zA-Z0-9_&.\\#-]{3,200}$") || !Int32.TryParse(field("Brightness"),out value) ||
                value<0 || value>100 || (type!="wmi" && type!="ddcci" && type!="ddc") ||
                name.IndexOf("VDD by MTT",StringComparison.OrdinalIgnoreCase)>=0)continue;
            yield return new Lamp{Id="tt:"+id,BuiltIn=type=="wmi",Name=type=="wmi"?"内置屏幕":(name==""?"外接显示器":name),Driver="Twinkle Tray",
                Value=value,Write=delegate(int v,bool c){
                    string path=Twinkle();if(path==null || c)throw new IOException();
                    Call(path,"--MonitorID=\""+id+"\" --Set="+v);
                }};
        }
    }
    static void AddWmi(List<Lamp> found){
        using(var q=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightness"))
        using(var all=q.Get()){
            foreach(ManagementObject m in all)using(m){
                if(!Convert.ToBoolean(m["Active"]))continue;
                string id=(string)m["InstanceName"];
                var levels=(byte[])m["Level"];
                found.Add(new Lamp{Id="wmi:"+id,BuiltIn=true,Name="内置屏幕",Driver="Windows",Value=Convert.ToInt32(m["CurrentBrightness"]),
                    Write=delegate(int v,bool c){
                        using(var search=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightnessMethods"))
                        using(var methods=search.Get()){
                            foreach(ManagementObject target in methods)using(target){
                                if(!String.Equals(id,target["InstanceName"] as string,StringComparison.OrdinalIgnoreCase))continue;
                                byte level=levels==null||levels.Length==0?(byte)v:levels.OrderBy(x=>Math.Abs(x-v)).First();
                                if(Convert.ToUInt32(target.InvokeMethod("WmiSetBrightness",new object[]{0u,level}))!=0)throw new IOException();
                                return;
                            }
                        }
                        throw new IOException("内屏已断开");
                    }});
            }
        }
    }
    internal static List<Lamp> Read(LightOptions options,DisplayMap map){
        var result=new List<Lamp>();
        if(map==null || !map.Physical)return result;
        if(!options.Native)try{
            string path=Twinkle();
            if(path!=null){
                var entries=ParseTwinkle(Call(path,"--List")).ToList();
                foreach(var l in entries){
                    if(entries.Count(e=>e.Id.IndexOf(l.Id,StringComparison.OrdinalIgnoreCase)>=0)!=1)continue;
                    if(l.BuiltIn?map.Has("内屏"):map.Has("实体屏")&&!options.Ddc)result.Add(l);
                }
            }
        }catch(Exception){}
        if(map.Has("内屏") && !result.Any(l=>l.BuiltIn))try{AddWmi(result);}catch(ManagementException){}catch(UnauthorizedAccessException){}
        if(options.Ddc && map.Has("实体屏"))ExternalLights.Read(map,result);
        return result;
    }
}

// Optional high-level monitor APIs only. Never send a power or input-source command.
internal static class ExternalLights {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Panel {internal IntPtr Handle;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string Name;}
    [StructLayout(LayoutKind.Sequential)]struct Point{internal int X,Y;}
    [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point p,uint flags);
    internal static IntPtr PrimaryMonitor(){return MonitorFromPoint(new Point(),0);}
    [DllImport("dxva2.dll")]static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h,out uint count);
    [DllImport("dxva2.dll")]static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h,uint count,[Out]Panel[] panels);
    [DllImport("dxva2.dll")]static extern bool DestroyPhysicalMonitors(uint count,[In]Panel[] panels);
    [DllImport("dxva2.dll")]static extern bool GetMonitorBrightness(IntPtr p,out uint min,out uint val,out uint max);
    [DllImport("dxva2.dll")]static extern bool SetMonitorBrightness(IntPtr p,uint value);
    [DllImport("dxva2.dll")]static extern bool GetMonitorContrast(IntPtr p,out uint min,out uint val,out uint max);
    [DllImport("dxva2.dll")]static extern bool SetMonitorContrast(IntPtr p,uint value);
    static bool Visit(DisplayMap map,int index,Action<IntPtr> use){
        if(index<0 || map.Kinds[index]!="实体屏" || map.DesktopSize(index)=="")return false;
        int offset=(int)DisplayMap.Read(map.Paths,72*index+12)*64;
        Point pt=new Point{X=(int)DisplayMap.Read(map.Modes,offset+28),Y=(int)DisplayMap.Read(map.Modes,offset+32)};
        var h=MonitorFromPoint(pt,0);uint n;
        // A cloned pair does not identify the individual physical display reliably.
        if(h==IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(h,out n) || n!=1)return false;
        var items=new Panel[n];if(!GetPhysicalMonitorsFromHMONITOR(h,n,items))return false;
        try{use(items[0].Handle);return true;}finally{DestroyPhysicalMonitors(n,items);}
    }
    static int Value(uint min,uint current,uint max){
        return min>=max || current<min || current>max?-1:(int)Math.Round((current-min)*100.0/(max-min));
    }
    internal static void Read(DisplayMap map,List<Lamp> result){
        for(int i=0;i<map.Count;i++){
            string key=map.Keys[i],name=map.Names[i];
            Visit(map,i,delegate(IntPtr h){
                uint a,b,c;
                if(!GetMonitorBrightness(h,out a,out b,out c))return;
                int value=Value(a,b,c);if(value<0)return;
                int contrast=GetMonitorContrast(h,out a,out b,out c)?Value(a,b,c):-1;
                result.Add(new Lamp{Id="ddc:"+key,Name=name,Driver="DDC/CI",Value=value,Contrast=contrast,
                    Write=delegate(int percent,bool isContrast){
                        var live=new DisplayApi().Query(false);
                        int j=Array.IndexOf(live.Keys,key);
                        if(j<0 || name!=live.Names[j] || !Visit(live,j,delegate(IntPtr handle){
                            uint low,v,high;
                            if(!(isContrast?GetMonitorContrast(handle,out low,out v,out high):GetMonitorBrightness(handle,out low,out v,out high))
                                || high<=low)throw new IOException();
                            uint target=low+(uint)Math.Round((high-low)*percent/100.0);
                            if(!(isContrast?SetMonitorContrast(handle,target):SetMonitorBrightness(handle,target)))throw new IOException();
                        }))throw new IOException();
                    }});
            });
        }
    }
}
