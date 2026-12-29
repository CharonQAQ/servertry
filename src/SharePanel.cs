using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

internal sealed partial class OptionsForm {
    Nearby discovery;
    LanLink shareLink;
    int shareSide=1;
    readonly DispatcherTimer shareTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
    int refreshNearby;
    string peerRows="";
    internal bool Sharing {get{return discovery!=null && discovery.Link!=null;}}
    void InitShare(){
        var board=Find<Canvas>("ShareMap");
        board.SizeChanged+=delegate{DrawPeerBoard();};
        for(int i=0;i<4;i++){int n=i;Btn("Side"+i).Click+=delegate{SetSide(n);};}
        SetSide(1);
        Btn("ShareStop").Click+=delegate{if(discovery==null)RefreshShare();else EndShare();};
        Btn("EnterPeer").Click+=delegate{if(shareLink!=null)StartPad(shareLink,32768);};
        Btn("ApproveInput").Click+=delegate{
            if(shareLink==null || shareLink.Sender || shareLink.Closed)return;
            Show("ApproveInput",false);shareLink.Allow();
        };
        shareTimer.Tick+=delegate{
            var link=shareLink;
            if(link!=null && link.Approved){
                if(ExitChord.ShareStopPressed()){EndShare();return;}
                if(!link.Closed)WatchBorder(link);
            }
            if(++refreshNearby>=25){refreshNearby=0;UpdatePeers();}
        };
        View.Closed+=delegate{EndShare();};
    }
    void Locked(object sender,SessionSwitchEventArgs e){
        if(e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.ConsoleDisconnect ||
           e.Reason==SessionSwitchReason.RemoteDisconnect)View.Dispatcher.BeginInvoke((Action)EndShare);
    }
    void SetSide(int n){
        if(pad!=null)return;
        shareSide=n;edgeReady=false;dwell=0;
        for(int i=0;i<4;i++)MarkSelection(Btn("Side"+i),i==n);
        DrawPeerBoard();
    }
    void DrawPeerBoard(){
        var c=Find<Canvas>("ShareMap");
        c.Children.Clear();
        if(c.ActualWidth<100)return;
        double w=Math.Min(120,(c.ActualWidth-38)/3),h=64,x=(c.ActualWidth-w)/2,y=(c.ActualHeight-h)/2;
        for(int i=0;i<2;i++){
            bool self=i==0;
            string name=self?"本机":shareLink==null?"另一台电脑":shareLink.Peer.Name;
            var label=new TextBlock{Text=name,FontSize=13,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,4,0)};
            label.SetResourceReference(TextBlock.ForegroundProperty,self?"Inverse":"Ink");
            var box=new Border{Child=label,Width=w,Height=h,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1)};
            box.SetResourceReference(Border.BackgroundProperty,self?"Ink":"Surface");box.SetResourceReference(Border.BorderBrushProperty,"Edge");
            double left=x+(self?0:shareSide==0?-w-8:shareSide==1?w+8:0);
            double top=y+(self?0:shareSide==2?-h-8:shareSide==3?h+8:0);
            Canvas.SetLeft(box,left);Canvas.SetTop(box,top);c.Children.Add(box);
            if(self)continue;
            box.Cursor=Cursors.SizeAll;Point start=new Point();
            box.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(c);box.CaptureMouse();e.Handled=true;};
            box.MouseMove+=(s,e)=>{
                if(!box.IsMouseCaptured)return;
                var delta=e.GetPosition(c)-start;
                Canvas.SetLeft(box,left+delta.X);Canvas.SetTop(box,top+delta.Y);
            };
            box.MouseLeftButtonUp+=(s,e)=>{
                if(!box.IsMouseCaptured)return;
                var p=e.GetPosition(c);box.ReleaseMouseCapture();
                double dx=p.X-w/2-x,dy=p.Y-h/2-y;
                SetSide(Math.Abs(dx)>Math.Abs(dy)?(dx<0?0:1):(dy<0?2:3));
            };
        }
    }
    void RefreshShare(){
        DrawPeerBoard();
        if(!View.IsVisible || discovery!=null || !ViewingShare)return;
        var owner=discovery=new Nearby();
        Btn("ShareStop").Content="停止发现";
        Txt("ShareTitle").Text="附近的电脑";
        Txt("ShareInfo").Text="正在查找同一局域网中的 servertry…";
        owner.Info=message=>View.Dispatcher.BeginInvoke((Action)delegate{
            if(discovery!=owner)return;
            if(owner.Closed)EndShare();
            if(shareLink==null)Txt("ShareInfo").Text=message;
        });
        owner.Status=(link,msg)=>View.Dispatcher.BeginInvoke((Action)delegate{
            if(discovery!=owner)return;
            if(link.Closed){
                if(shareLink==null || shareLink==link){EndShare();Txt("ShareInfo").Text=msg;}
                return;
            }
            shareLink=link;
            Show("PeerList",false);Show("ShareArrangement",link.Sender);
            Btn("ShareStop").Content="断开";
            if(msg.StartsWith("verify:")){
                Txt("ShareTitle").Text=link.Sender?"等待对方允许":"收到控制请求";
                Txt("ShareInfo").Text=link.Peer.Label+"\n请核对两端标识相同。"+(link.Sender?"对方允许后即可跨屏。":"允许后，对方可操作本机桌面。仅接受你认识的设备。");
                Txt("PeerIdentity").Text=msg.Substring(7);Show("PeerIdentity",true);
                Show("ApproveInput",!link.Sender);
            }else if(msg=="ready"){
                Show("PeerIdentity",false);Show("ApproveInput",false);
                Txt("ShareTitle").Text=link.Sender?(link.Peer.MouseOnly?"仅鼠标   ·   ":"已连接   ·   ")+link.Peer.Name:link.Peer.MouseOnly?"正在接收鼠标":"正在接收键鼠";
                Txt("ShareInfo").Text=link.Sender?"将鼠标移向选定边缘，停留片刻即可控制对方。":"已允许 "+link.Peer.Label+" 控制本机。按 F12 随时断开。";
                DrawPeerBoard();
                Show("EnterPeer",link.Sender);
                if(!link.Sender)ShowNotice(link);
            }
        });
        owner.Input=(link,t,a,b)=>{
            if(View.Dispatcher.HasShutdownStarted)return;
            View.Dispatcher.Invoke((Action)delegate{
                if(discovery!=owner || link!=shareLink || link.Closed || !link.Approved)return;
                try{if(link.Sender)ReturnHome();else receiver.Receive(link,t,a,b);}
                catch{EndShare();Txt("ShareInfo").Text="系统拒绝输入，已断开。";}
            });
        };
        SystemEvents.SessionSwitch+=Locked;
        shareTimer.Start();owner.Start();
    }
    internal bool ViewingShare{get{return Find<StackPanel>("SharePanel").Visibility==Visibility.Visible;}}
    void UpdatePeers(){
        if(discovery==null || shareLink!=null)return;
        if(discovery.Closed){string msg=Txt("ShareInfo").Text;EndShare();Txt("ShareInfo").Text=msg;return;}
        var peers=discovery.Peers();
        string key=String.Join(";",peers.Select(p=>p.Label+p.Pin));
        if(key==peerRows)return;
        peerRows=key;
        var rows=Find<StackPanel>("PeerList");rows.Children.Clear();
        foreach(var p in peers){
            var peer=p;
            var row=new DockPanel{Margin=new Thickness(0,8,0,0)};
            var connect=new Button{Content="请求接入",Margin=new Thickness(8,0,0,0)};
            DockPanel.SetDock(connect,Dock.Right);row.Children.Add(connect);
            row.Children.Add(new TextBlock{Text=peer.Label,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
            connect.Click+=delegate{
                if(discovery==null || discovery.Link!=null)return;
                var latest=discovery.Peers().FirstOrDefault(v=>v.Pin==peer.Pin && v.Address.Equals(peer.Address));
                if(latest!=null){discovery.Connect(latest);Txt("ShareInfo").Text="正在连接 "+peer.Name+"…";}
            };
            rows.Children.Add(row);
        }
    }
    internal void EndShare(){
        if(discovery==null && shareLink==null)return;
        SystemEvents.SessionSwitch-=Locked;
        shareTimer.Stop();ReturnHome();receiver.Release();
        var old=discovery;discovery=null;
        if(old!=null)old.Dispose();
        shareLink=null;edgeReady=false;dwell=0;
        var tip=notice;notice=null;if(tip!=null)tip.Close();
        Btn("ShareStop").Content="开始发现";
        Txt("ShareTitle").Text="键鼠共享已关闭";
        Txt("ShareInfo").Text="点击开始发现，在局域网内查找电脑。";
        peerRows="";Find<StackPanel>("PeerList").Children.Clear();
        Show("PeerList",true);Show("ShareArrangement",true);
        Show("EnterPeer",false);Show("ApproveInput",false);Show("PeerIdentity",false);DrawPeerBoard();
    }
}
