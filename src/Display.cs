using System;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Windows CCD, non-virtual-mode-aware ABI: path=72 bytes, mode=64 bytes.
// Keep the original buffers intact for rollback. Server routes are temporary.
internal sealed class DisplayMap
{
    internal byte[] Paths, Modes;
    internal bool VirtualClone, StandbyVdd;
    internal string[] Keys, Kinds, Names;
    internal int Count {get{return Paths.Length/72;}}
    internal bool Has(string kind){return Array.IndexOf(Kinds,kind)>=0;}
    internal bool OnlyVdd {get{return Count==1 && Kinds[0]=="VDD";}}
    internal bool PanelOnly {get{return Count==1 && Kinds[0]=="内屏";}}
    internal bool PanelClone {
        get{
            if(Count!=2 || !Has("内屏") || !Has("VDD") || DesktopSize(0)=="")return false;
            // Adapter LUID, source ID and source mode must all refer to one desktop.
            for(int i=0;i<16;i+=4)if(Read(Paths,i)!=Read(Paths,i+72))return false;
            return (Read(Paths,68)&1)!=0 && (Read(Paths,140)&1)!=0;
        }
    }
    internal DisplayMap PanelPath(){
        if(!PanelClone)throw new InvalidOperationException("只能解除内屏和独立虚拟屏之间的复制。");
        return ActiveOutput(Array.IndexOf(Kinds,"内屏"),false);
    }
    internal bool SameSnapshot(DisplayMap other){
        return other!=null && Keys.SequenceEqual(other.Keys) && Paths.SequenceEqual(other.Paths)
            && Modes.SequenceEqual(other.Modes);
    }
    internal DisplayMap ActiveOutput(int index,bool recenter){
        if(DesktopSize(index)=="" || (Read(Paths,72*index+68)&1)==0)
            throw new InvalidOperationException("无法确认活动显示路径。");
        var panel=Select(index);
        Buffer.BlockCopy(Paths,72*index,panel.Paths,0,72);
        int source=checked((int)Read(panel.Paths,12)*64);
        int target=checked((int)Read(panel.Paths,32)*64);
        panel.Modes=new byte[128];
        Buffer.BlockCopy(Modes,source,panel.Modes,0,64);
        Buffer.BlockCopy(Modes,target,panel.Modes,64,64);
        if(recenter){Put(panel.Modes,28,0);Put(panel.Modes,32,0);}
        if(Read(panel.Modes,64)!=2 || Read(panel.Modes,28)!=0 || Read(panel.Modes,32)!=0)
            throw new InvalidOperationException("无法确认主屏模式。");
        Put(panel.Paths,12,0);Put(panel.Paths,32,1);
        return panel;
    }
    internal bool PanelMatches(DisplayMap after){
        if(!PanelOnly || !SameDesktop(after))return false;
        return Read(Paths,40)==Read(after.Paths,40) &&
            (ulong)Read(Paths,48)*Read(after.Paths,52)==(ulong)Read(after.Paths,48)*Read(Paths,52);
    }
    internal bool Restored(DisplayMap now){
        if(!SameDesktop(now))return false;
        if(!PanelOnly)return true;
        // Some drivers report no refresh timing. Only compare a known signal.
        if(Read(Paths,52)==0 || Read(Paths,48)==0)return true;
        return Read(now.Paths,52)!=0 && PanelMatches(now);
    }
    internal bool Physical {get{return Has("内屏") || Has("实体屏");}}
    internal string Layout {get{return String.Join("|",Keys.OrderBy(x=>x).ToArray());}}
    // The source mode is the size of the desktop. The panel signal can stay
    // at native resolution while Windows scales a smaller desktop onto it.
    internal string DesktopSize(int index){
        if(index<0 || index>=Count || Modes==null)return "";
        uint source=Read(Paths,index*72+12);
        if(source>=Modes.Length/64)return "";
        int pos=(int)source*64;
        if(Read(Modes,pos)!=1)return "";
        uint w=Read(Modes,pos+16),h=Read(Modes,pos+20);
        return w==0||h==0?"":w+" × "+h;
    }
    internal bool SameDesktop(DisplayMap other){
        if(other==null || Layout!=other.Layout || !Physical)return false;
        for(int i=0;i<Count;i++){
            if(Kinds[i]!="内屏" && Kinds[i]!="实体屏")continue;
            string size=DesktopSize(i);
            if(size=="" || size!=other.DesktopSize(Array.IndexOf(other.Keys,Keys[i])))return false;
        }
        return true;
    }
    internal static uint Read(byte[] buf,int pos){return BitConverter.ToUInt32(buf,pos);}
    internal static void Put(byte[] buf,int pos,uint val){Buffer.BlockCopy(BitConverter.GetBytes(val),0,buf,pos,4);}
    internal DisplayMap Select(int i)
    {
        var b=new byte[72];Buffer.BlockCopy(Paths,72*i,b,0,72);
        bool active=(Read(b,68)&1)!=0;
        // Empty mode references ask Windows for compatible timings on this path.
        Put(b,12,UInt32.MaxValue);Put(b,32,UInt32.MaxValue);
        Put(b,16,0); Put(b,64,0); Put(b,68,1);
        if(!active){Put(b,40,1);Put(b,44,128);}
        Put(b,48,0);Put(b,52,0);Put(b,56,0);
        return new DisplayMap{Paths=b,Modes=new byte[0],Keys=new[]{Keys[i]},Kinds=new[]{Kinds[i]},Names=new[]{Names[i]}};
    }
    internal DisplayMap WithPanelSize(DisplayMap original){
        if(!OnlyVdd || !original.PanelOnly || original.DesktopSize(0)=="")return null;
        var t=Select(0);
        t.Modes=new byte[64];
        Put(t.Modes,0,1);
        Buffer.BlockCopy(t.Paths,8,t.Modes,4,4);
        Buffer.BlockCopy(t.Paths,0,t.Modes,8,8);
        int offset=checked((int)Read(original.Paths,12)*64);
        Buffer.BlockCopy(original.Modes,offset+16,t.Modes,16,8);
        Put(t.Modes,24,4);
        Put(t.Paths,12,0);
        return t;
    }
    internal DisplayMap Flexible()
    {
        var b=(byte[])Paths.Clone();
        for(int i=0;i<Count;i++){
            int offset=i*72;
            Put(b,offset+12,UInt32.MaxValue);Put(b,offset+32,UInt32.MaxValue);
            Put(b,offset+48,0);Put(b,offset+52,0);Put(b,offset+56,0);
        }
        return new DisplayMap{Paths=b,Modes=new byte[0],Keys=Keys,Kinds=Kinds,Names=Names};
    }
}

internal partial class DisplayApi
{
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out]byte[] p,ref uint modes,[Out]byte[] m,IntPtr db);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out] byte[] data);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint paths,[In] byte[] p,uint modes,[In] byte[] m,uint flags);

    static string Info(byte[] path,int offset,int type,int length,int start)
    {
        byte[] q=new byte[length];
        DisplayMap.Put(q,0,(uint)type);DisplayMap.Put(q,4,(uint)length);
        Buffer.BlockCopy(path,offset,q,8,12);
        if(DisplayConfigGetDeviceInfo(q)!=0)return "";
        return Encoding.Unicode.GetString(q,start,q.Length-start).Split('\0')[0];
    }
    internal static string Kind(string instance,string[] ids,uint technology)
    {
        if(ids.Any(id=>id.Equals(@"Root\MttVDD",StringComparison.OrdinalIgnoreCase)||id.Equals("MttVDD",StringComparison.OrdinalIgnoreCase)))return "VDD";
        if(ids.Any(id=>id.IndexOf("GameViewer",StringComparison.OrdinalIgnoreCase)>=0))return "UU";
        if(!instance.StartsWith(@"PCI\",StringComparison.OrdinalIgnoreCase))return "其他";
        if(technology==0x80000000 || technology==11 || technology==6 || technology==13)return "内屏";
        if(technology==5 || technology==10 || technology==4 || technology==0)return "实体屏";
        return "其他";
    }
    internal virtual DisplayMap Query(bool all)
    {
        uint flag=all?1u:2u;
        for(int retry=0;retry<4;retry++){
            uint p,m;
            int e=GetDisplayConfigBufferSizes(flag,out p,out m);
            if(e!=0||p>4096||m>16384)throw new InvalidOperationException("无法读取显示配置 ("+e+")");
            var map=new DisplayMap{Paths=new byte[p*72],Modes=new byte[m*64]};
            e=QueryDisplayConfig(flag,ref p,map.Paths,ref m,map.Modes,IntPtr.Zero);
            if(e==122)continue;
            if(e!=0)throw new InvalidOperationException("显示配置查询失败 ("+e+")");
            Array.Resize(ref map.Paths,(int)p*72); Array.Resize(ref map.Modes,(int)m*64);
            map.Keys=new string[p]; map.Kinds=new string[p]; map.Names=new string[p];
            for(int i=0;i<p;i++){
                int target=72*i+20;
                var adapter=Info(map.Paths,target,4,276,20);
                string[] parts=adapter.Split('#');
                string instance=parts.Length>=3?String.Join(@"\",parts,0,3).Replace(@"\\?\", "").ToUpperInvariant():"";
                string[] ids=null;
                if(instance.Length>0)using(var reg=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+instance)){
                    if(reg!=null)ids=reg.GetValue("HardwareID") as string[];
                }
                uint tech=DisplayMap.Read(map.Paths,target+16);
                map.Kinds[i]=Kind(instance,ids??new string[0],tech);
                string name=Info(map.Paths,target,2,420,36);
                map.Names[i]=String.IsNullOrWhiteSpace(name)?map.Kinds[i]:name;
                map.Keys[i]=instance+":"+DisplayMap.Read(map.Paths,target+8)+":"+map.Kinds[i];
            }
            return map;
        }
        throw new InvalidOperationException("显示器正在变化，请稍后刷新。");
    }
    internal virtual bool UuSignal(){return UuPrivacy.Visible();}
    internal virtual bool Blocked(){return SystemInformation.TerminalServerSession || UuSignal();}
    internal virtual int Config(DisplayMap map,bool apply,bool flexible)
    {
        // SDC_USE_SUPPLIED_DISPLAY_CONFIG | (SDC_VALIDATE or SDC_APPLY).
        // Never persist a temporary server route.
        uint flags=0x20u|(apply?0x80u:0x40u)|(flexible?0x400u:0u);
        if(map.VirtualClone)flags|=0x8000u; // SDC_VIRTUAL_MODE_AWARE for a temporary clone group
        return SetDisplayConfig((uint)map.Count,map.Paths,(uint)map.Modes.Length/64,map.Modes.Length>0?map.Modes:null,flags);
    }
    internal virtual int SaveLayout(DisplayMap layout){
        if(Blocked() || !layout.Physical || layout.Has("UU") || !layout.SameSnapshot(Query(false)))return 87;
        return SetDisplayConfig((uint)layout.Count,layout.Paths,(uint)layout.Modes.Length/64,layout.Modes,0x2a0);
    }
    internal virtual int SavePanel(DisplayMap panel){
        if(!panel.PanelOnly || Blocked() || !panel.PanelMatches(Query(false)))return 87;
        // Only the explicitly requested, already live local panel may be persisted.
        return SetDisplayConfig(1,panel.Paths,(uint)panel.Modes.Length/64,panel.Modes,0x20u|0x80u|0x200u);
    }
}

internal static class NormalDisplay
{
    internal static DisplayMap Check(DisplayApi api,DisplayMap before){
        if(api.Blocked() || !before.PanelClone)
            throw new InvalidOperationException("请确认已断开远程，且只有内屏和独立虚拟屏在复制显示。");
        var panel=before.PanelPath();
        if(api.Config(before,false,false)!=0 || api.Config(panel,false,false)!=0)
            throw new InvalidOperationException("Windows 未通过内屏或原布局预检。");
        return panel;
    }
    internal static DisplayMap Separate(DisplayApi api,DisplayMap before,bool save){
        var panel=Check(api,before);
        var live=api.Query(false);
        if(!live.PanelClone || !before.SameDesktop(live) || !panel.PanelMatches(live.PanelPath()) || api.Blocked())
            throw new InvalidOperationException("显示布局已变化，请刷新。");
        if(api.Config(panel,true,false)!=0)throw new InvalidOperationException("未能切换到内屏。");
        bool verified=false;
        try{
            for(int n=0;n<12;n++){
                if(n>0)System.Threading.Thread.Sleep(150);
                var current=api.Query(false);
                if(current.Has("UU") || api.Blocked())throw new InvalidOperationException("远程正在连接，停止更改。");
                if(panel.PanelMatches(current)){verified=true;break;}
            }
            if(!verified)throw new InvalidOperationException("未能核对内屏的分辨率和刷新率。");
            if(save && api.SavePanel(panel)!=0)throw new InvalidOperationException("本次已解除复制，但 Windows 没有保存该布局。");
            return panel;
        }finally{
            if(!verified && !api.Blocked()){
                var current=api.Query(false);
                if(current.Count==0 || current.Layout==panel.Layout)api.Config(before,true,false);
            }
        }
    }
}

internal sealed class DisplayPlan
{
    internal DisplayMap Original,Target;
    internal int PanelScale,VirtualScale;
    internal string Reason,Summary;
    internal string Key {get{return Ready?Convert.ToBase64String(Encoding.UTF8.GetBytes(Original.Layout+">"+Target.Layout)):"";}}
    internal bool Ready {get{return Reason==null && Target!=null;}}
    internal bool AutomaticMode {get{return Target.Modes.Length==0;}}
    internal bool KnownClone(DisplayMap current){
        if(!Ready || !Original.PanelOnly || !current.PanelClone)return false;
        int panel=Array.IndexOf(current.Kinds,"内屏"), vdd=1-panel;
        return Original.Keys[0]==current.Keys[panel] && IsTarget(current.Select(vdd));
    }
    internal bool IsPanelPair(DisplayMap current){
        if(!Ready || !Original.PanelOnly || current.Count!=2 || !current.Has("内屏") || !current.Has("VDD"))return false;
        int i=Array.IndexOf(current.Kinds,"内屏");
        return current.Keys[i]==Original.Keys[0] && IsTarget(current.Select(1-i));
    }
    internal bool Mirrored(DisplayMap current){
        if(!IsPanelPair(current))return false;
        var first=DesktopRegion.Source(current,0);
        return !first.IsEmpty && first.X==0 && first.Y==0 && first==DesktopRegion.Source(current,1)
            && current.DesktopSize(0)==Original.DesktopSize(0);
    }
    internal DisplayMap MirrorRequest(DisplayMap current){
        if(!Original.PanelOnly || !IsTarget(current) || current.DesktopSize(0)=="" ||
            current.DesktopSize(0)!=Original.DesktopSize(0))return null;
        var paths=new byte[144];
        Buffer.BlockCopy(current.Select(0).Paths,0,paths,0,72);
        Buffer.BlockCopy(Original.Select(0).Paths,0,paths,72,72);
        // No source mode index. Both paths use clone group zero, even across adapters.
        for(int i=0;i<2;i++)DisplayMap.Put(paths,i*72+12,0xffff0000u);
        return new DisplayMap{Paths=paths,Modes=new byte[0],VirtualClone=true,
            Kinds=new[]{"VDD","内屏"},Names=new[]{current.Names[0],Original.Names[0]},Keys=new[]{current.Keys[0],Original.Keys[0]}};
    }
    internal bool IsTarget(DisplayMap current)
    {
        if(!Ready || !Target.OnlyVdd || !current.OnlyVdd)return false;
        if(current.Layout==Target.Layout)return true;
        // On the hybrid GPU, the same MttVDD moves from the clone path
        // to its own adapter. Windows gives that path a different target ID.
        // Preflight requires a single VDD. Match the PnP instance and monitor
        // name after switching, never another adapter or an extra screen.
        string device=Target.Keys[0].Split(':')[0];
        return device.StartsWith(@"ROOT\DISPLAY\",StringComparison.OrdinalIgnoreCase)
            && current.Keys[0].StartsWith(device+":",StringComparison.OrdinalIgnoreCase)
            && Target.Names[0]==current.Names[0];
    }
    internal static DisplayPlan Inspect(DisplayApi api)
    {
        var plan=new DisplayPlan();
        try{
            var active=plan.Original=api.Query(false);
            if(active.PanelOnly)plan.PanelScale=api.Scale(active);
            var all=api.Query(true);
            var candidates=new List<int>();
            for(int i=0;i<all.Count;i++)
                if(all.Kinds[i]=="VDD" && DisplayMap.Read(all.Paths,72*i+60)!=0)candidates.Add(i);
            plan.Summary="当前输出  ·  "+String.Join("、",active.Kinds.Distinct().Select(k=>k=="UU"?"UU 虚拟屏":k).ToArray())+
              (active.Has("内屏")?"  "+active.DesktopSize(Array.IndexOf(active.Kinds,"内屏")):"")+
              (active.PanelOnly?(plan.PanelScale>0?"  ·  "+plan.PanelScale+"%":"  ·  缩放未知"):"")+
              "\n独立虚拟屏  ·  "+(active.PanelClone?"正在复制内屏":active.Has("VDD")?"正在输出":
                candidates.Count>0?"已待命，未参与桌面输出":"未检测到可用的 MttVDD");
            if(api.Blocked()||active.Has("UU"))
                plan.Reason="检测到远程显示占用。请在本机断开远程后再检查。";
            else if(active.PanelClone)
                plan.Reason="请先解除复制，保留内屏作为普通模式的显示器。";
            else if(active.Has("VDD") && active.Physical)
                plan.Reason="独立虚拟屏正在扩展桌面。请先在 Windows 显示设置中断开虚拟屏。";
            else if(!active.Physical || active.Has("其他"))
                plan.Reason="当前没有可验证的实体屏恢复路径。";
            else if(!active.SameDesktop(active))
                plan.Reason="无法确认实体屏的原始桌面分辨率，已暂停接管。";
            else if(candidates.Count==0)
                plan.Reason="需要独立的 Virtual Display Driver 和一块可用虚拟屏。";
            else if(candidates.Select(i=>all.Keys[i]).Distinct().Count()!=1)
                plan.Reason="请只配置一块独立虚拟屏。";
            else if(api.Config(active,false,false)!=0)
                plan.Reason="Windows 未通过原显示布局的恢复预检。";
            else{
                foreach(int i in candidates.OrderByDescending(j=>DisplayMap.Read(all.Paths,j*72+68)&1)){
                    var target=all.Select(i);
                    var native=target.WithPanelSize(active);
                    if(native!=null && api.Config(native,false,false)==0){plan.Target=native;break;}
                    if(plan.Target==null && api.Config(target,false,true)==0)plan.Target=target;
                }
                if(plan.Target==null)plan.Reason="Windows 未通过虚拟屏独立输出预检。";
                else plan.Summary+="\n接管分辨率  ·  "+(plan.AutomaticMode?"由 Windows 选择":plan.Target.DesktopSize(0));
            }
        }catch(Exception e){plan.Reason=e.Message;}
        return plan;
    }
}
