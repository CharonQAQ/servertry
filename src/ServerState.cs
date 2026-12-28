using System;
using System.Text;
using System.Drawing;
using System.Windows.Forms;

// Immutable snapshots exchanged on the existing private worker pipe. No device IDs,
// application titles, or remote credentials are recorded.
internal sealed class OutputState {
    internal readonly string Kind, Detail;
    internal OutputState(string kind,string detail){Kind=kind;Detail=detail;}
    internal static readonly OutputState Pending=new OutputState("pending","正在读取活动显示器…");
    internal static readonly OutputState Unknown=new OutputState("unknown","暂时无法读取显示布局，正在重试。");
    internal bool Warning {get{return Kind!="solo" && Kind!="mirror" && Kind!="pending";}}
    internal string Title {
        get{switch(Kind){
            case "mirror":return "内屏与独立虚拟屏同步显示";
            case "solo":return "仅独立虚拟屏输出";
            case "size":return "虚拟屏分辨率已变化";
            case "uu-panel":return "UU 虚拟屏和实体屏同时输出";
            case "uu":return "UU 虚拟屏正在输出";
            case "panel":return "实体屏已重新输出";
            case "other":return "显示布局已变化";
            case "unknown":return "正在核对显示状态";
            default:return "正在启动接管";
        }}
    }
    internal string Advice {
        get{switch(Kind){
            case "uu-panel":case "uu":return "请在 UU 中选择「不关闭本机屏幕」。servertry 会等待 UU 释放显示，不强制切换。";
            case "panel":return "本机可能显示桌面。请检查远程软件的关屏选项和当前显示布局。";
            case "size":return "请核对远端分辨率。为避免断流，本次接管不强制改回。";
            case "other":case "unknown":return "请检查实体屏和显示连接。";
            default:return "";
        }}
    }
    internal static OutputState From(DisplayPlan plan,DisplayMap now){
        if(now==null || now.Count==0)return Unknown;
        string[] lines=new string[now.Count];
        for(int i=0;i<now.Count;i++){
            string type=now.Kinds[i];
            string name=type=="VDD"?"独立虚拟屏":type=="UU"?"UU 虚拟屏":type;
            string size=now.DesktopSize(i);
            lines[i]=name+"  "+(size==""?"分辨率未知":size);
        }
        string detail=String.Join("   ·   ",lines);
        if(plan.IsTarget(now)){
            if(now.DesktopSize(0)=="")return Unknown;
            if(!plan.AutomaticMode && now.DesktopSize(0)!=plan.Target.DesktopSize(0))
                return new OutputState("size",detail+"   ·   预期 "+plan.Target.DesktopSize(0));
            return new OutputState("solo",detail);
        }
        return new OutputState(now.Has("UU")?(now.Physical?"uu-panel":"uu"):now.Physical?"panel":"other",detail);
    }
    internal string Wire(){return "layout="+Kind+"|"+Convert.ToBase64String(Encoding.UTF8.GetBytes(Detail));}
    internal static OutputState Parse(string line){
        try{
            int split=line.IndexOf('|');
            if(split<8 || !line.StartsWith("layout="))return Unknown;
            return new OutputState(line.Substring(7,split-7),Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(split+1))));
        }catch(FormatException){return Unknown;}
    }
}

internal sealed class RouteAlert {
    string kind="";
    int samples,normal;
    bool notified;
    // Show changed state immediately in settings. Notify once per sustained conflict.
    internal bool Sample(OutputState state){
        if(!state.Warning){
            if(++normal>=3){notified=false;kind="";samples=0;}
            return false;
        }
        normal=0;
        if(kind!=state.Kind){kind=state.Kind;samples=0;}
        if(++samples<2 || notified)return false;
        notified=true;return true;
    }
}

// This marker is deliberately not part of normal, unlimited server mode.
internal sealed class DirectMarker : Form {
    readonly Label description=new Label();
    readonly Button confirm=new Button();
    internal DirectMarker(RouteSession session){
        Text="servertry · 直连测试";
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        TopMost=true;ShowInTaskbar=false;
        BackColor=Color.FromArgb(24,24,24);
        ForeColor=Color.White;
        Font=new Font("Microsoft YaHei UI",20,FontStyle.Regular,GraphicsUnit.Pixel);
        ClientSize=new Size(648,272);
        var heading=new Label{Text="servertry   /   虚拟屏直连测试",Bounds=new Rectangle(30,20,595,48),Font=new Font(Font.FontFamily,29,FontStyle.Bold,GraphicsUnit.Pixel)};
        description.Bounds=new Rectangle(30,76,595,40);description.ForeColor=Color.LightGray;
        confirm.Bounds=new Rectangle(30,123,588,68);confirm.BackColor=Color.FromArgb(250,250,250);
        confirm.ForeColor=Color.FromArgb(16,16,16);confirm.FlatStyle=FlatStyle.Flat;confirm.FlatAppearance.BorderSize=0;
        confirm.Text="我在远端看到了这块屏";confirm.TabStop=false;
        confirm.Click+=delegate{if(session.ConfirmDirect(new DisplayApi()))UpdateStatus(session);else description.Text="显示布局正在变化，请稍后再试。";};
        var help=new Label{Text="点击后请断开远程    ·    按住 1、2、3 再按 Esc 结束",Bounds=new Rectangle(30,213,600,46)};
        Controls.AddRange(new Control[]{heading,description,confirm,help});
    }
    internal void UpdateStatus(RouteSession session){
        if(IsDisposed)return;
        var status=session.Output;
        if(session.Cancelled || status.Kind!="solo"){if(Visible)Hide();return;}
        var screen=Screen.PrimaryScreen;
        if(screen==null)return;
        var r=screen.WorkingArea;
        if(r.Width<Width || r.Height<Height){if(Visible)Hide();return;}
        Location=new Point(r.Left+(r.Width-Width)/2,r.Top+(r.Height-Height)/2);
        description.Text=status.Detail+"   ·   剩余 "+session.Remaining+" 秒";
        if(session.Confirmed){confirm.Text="已收到点击，请断开远程";confirm.Enabled=false;}
        if(!Visible)Show();
    }
}
