using System;
using System.Runtime.InteropServices;
using System.Threading;

// CCD returns offsets relative to the recommended step on this particular source.
// Never transfer those offsets between adapters, or assume a custom DPI is a step.
internal sealed class ScaleRange {
    static readonly int[] steps={100,125,150,175,200,225,250,300,350,400,450,500};
    internal static readonly int[] Choices={0,100,125,150,175,200,225,250,300};
    internal readonly int Current;
    readonly int min,max;
    internal ScaleRange(int low,int position,int high,uint dpi){
        min=low;max=high;
        if(low>0 || low<=-steps.Length || high<0 || high>=steps.Length+low ||
            position<low || position>high)return;
        int value=steps[position-low];
        if(dpi==value*96/100)Current=value;
    }
    internal bool Offset(int percent,out int relative){
        int i=Array.IndexOf(steps,percent);
        relative=0;
        if(Current==0 || i<0 || i>max-min)return false;
        relative=i+min;
        return true;
    }
}

internal partial class DisplayApi {
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo([In]byte[] data);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int kind,out uint x,out uint y);
    static byte[] ScalePacket(DisplayMap map,int type,int length){
        var b=new byte[length];
        DisplayMap.Put(b,0,unchecked((uint)type));DisplayMap.Put(b,4,(uint)length);
        Buffer.BlockCopy(map.Paths,0,b,8,12);
        return b;
    }
    // Undocumented source requests (-3/-4). Require agreement with effective DPI.
    // Only a single active built-in panel or the verified MttVDD may be targeted.
    ScaleRange Range(DisplayMap map){
        if((!map.PanelOnly && !map.OnlyVdd) || map.DesktopSize(0)=="" ||
            (DisplayMap.Read(map.Paths,68)&1)==0)return null;
        var b=ScalePacket(map,-3,32);
        if(DisplayConfigGetDeviceInfo(b)!=0)return null;
        uint x,y;
        if(GetDpiForMonitor(ExternalLights.PrimaryMonitor(),0,out x,out y)!=0 || x!=y)return null;
        return new ScaleRange(BitConverter.ToInt32(b,20),BitConverter.ToInt32(b,24),BitConverter.ToInt32(b,28),x);
    }
    internal virtual int Scale(DisplayMap map){
        try{var range=Range(map);return range==null?0:range.Current;}
        catch(Exception){return 0;}
    }
    internal virtual bool SetScale(DisplayMap map,int percent){
        var range=Range(map);
        int offset;
        if(range==null || !range.Offset(percent,out offset))return false;
        var b=ScalePacket(map,-4,24);
        DisplayMap.Put(b,20,unchecked((uint)offset));
        if(!map.SameSnapshot(Query(false)) || Blocked())return false;
        return range.Current==percent || DisplayConfigSetDeviceInfo(b)==0;
    }
}

internal static class RouteScale {
    // Wait for the display path and DPI to settle. At most one write per transition.
    internal static bool Apply(DisplayApi api,DisplayPlan plan,bool panel){
        int wanted=panel?plan.PanelScale:plan.VirtualScale;
        if(wanted==0)return true;
        if(!plan.Original.PanelOnly || plan.PanelScale==0)return false;
        bool sent=false;
        int previous=0;
        try{
            for(int i=0;i<9;i++){
                if(i>0)Thread.Sleep(125);
                if(api.Blocked())return false;
                var now=api.Query(false);
                if(panel?!plan.Original.Restored(now):!plan.IsTarget(now) ||
                    (!plan.AutomaticMode && now.DesktopSize(0)!=plan.Target.DesktopSize(0)))return false;
                int current=api.Scale(now);
                if(current!=0 && current==previous){
                    if(current==wanted)return true;
                    if(!sent){
                        if(api.Blocked() || !now.SameSnapshot(api.Query(false)) || !api.SetScale(now,wanted))return false;
                        sent=true;
                    }
                }
                previous=current;
            }
        }catch(Exception){}
        return false;
    }
}
