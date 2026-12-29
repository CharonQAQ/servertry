using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Win=System.Windows.Forms;
using P=System.Drawing.Point;
using R=System.Drawing.Rectangle;

// Ordinary interactive desktop only. No hooks, background text capture, services or elevation.
internal sealed class DeskInput {
    [StructLayout(LayoutKind.Sequential)]struct MouseData {internal int x,y,data;internal uint flags,time;internal UIntPtr extra;}
    [StructLayout(LayoutKind.Sequential)]struct KeyData {internal ushort key,scan;internal uint flags,time;internal UIntPtr extra;}
    [StructLayout(LayoutKind.Explicit)]struct Payload {
        [FieldOffset(0)] internal MouseData mouse;
        [FieldOffset(0)] internal KeyData keyboard;
    }
    [StructLayout(LayoutKind.Sequential)]struct Input {internal uint type;internal Payload data;}
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint n,Input[] events,int bytes);
    readonly HashSet<int> keys=new HashSet<int>(),buttons=new HashSet<int>();
    int side;bool active;
    static void Submit(Input input){
        if(SendInput(1,new[]{input},Marshal.SizeOf(typeof(Input)))!=1)throw new InvalidOperationException("当前桌面拒绝输入");
    }
    static void KeyEvent(int key,bool down){
        bool ext=key>=33 && key<=46 || key==111 || key==163 || key==165;
        var input=new Input{type=1};
        input.data.keyboard=new KeyData{key=(ushort)key,flags=(uint)((ext?1:0)|(down?0:2))};
        Submit(input);
    }
    static void MouseEvent(uint flags,int data){
        var input=new Input();input.data.mouse=new MouseData{flags=flags,data=data};Submit(input);
    }
    internal static P Entry(R r,int from,int fraction,int inset){
        int x=r.Left+(int)Math.Round((r.Width-1)*(fraction/65535.0));
        int y=r.Top+(int)Math.Round((r.Height-1)*(fraction/65535.0));
        return from<2?new P(from==0?r.Right-1-inset:r.Left+inset,y):new P(x,from==2?r.Bottom-1-inset:r.Top+inset);
    }
    internal static bool AtEdge(R r,P p,int edge){
        return edge==0?p.X<=r.Left:edge==1?p.X>=r.Right-1:edge==2?p.Y<=r.Top:p.Y>=r.Bottom-1;
    }
    internal void Release(){
        active=false;
        foreach(int k in keys)try{KeyEvent(k,false);}catch{}
        foreach(int b in buttons)try{MouseEvent(4u<<(2*b),0);}catch{}
        keys.Clear();buttons.Clear();
    }
    internal void Receive(LanLink link,int kind,int a,int b){
        if(link.Closed || !link.Approved || link.Sender || !LanLink.Valid(false,kind,a,b))return;
        var rect=Win.SystemInformation.VirtualScreen;
        if(kind==1){
            Release();side=a;active=true;
            Win.Cursor.Position=Entry(rect,side,b,12);return;
        }
        if(!active)return;
        if(kind==6){Release();return;}
        if(kind==2){
            P p=Win.Cursor.Position;
            int x=Math.Min(rect.Right-1,Math.Max(rect.Left,p.X+a)),y=Math.Min(rect.Bottom-1,Math.Max(rect.Top,p.Y+b));
            Win.Cursor.Position=new P(x,y);
            int delta=side<2?a:b;
            if(buttons.Count==0 && (side%2==0?delta>0:delta<0) && AtEdge(rect,new P(x,y),side^1)){
                Release();link.Send(7);
            }
        }else if(kind==3){
            if(b==1){buttons.Add(a);MouseEvent(2u<<(a*2),0);}
            else if(buttons.Remove(a))MouseEvent(4u<<(a*2),0);
        }else if(kind==4)MouseEvent(0x800,a);
        else if(kind==5 && !link.Peer.MouseOnly){
            if(b==1){keys.Add(a);KeyEvent(a,true);}
            else if(keys.Remove(a))KeyEvent(a,false);
        }
    }
}
internal sealed partial class OptionsForm {
    readonly DeskInput receiver=new DeskInput();
    Window pad,notice;
    P parked,center;
    int dwell;
    bool edgeReady;
    void WatchBorder(LanLink link){
        if(pad!=null || !link.Sender || !link.Approved || link.Closed)return;
        R r=Win.SystemInformation.VirtualScreen;var point=Win.Cursor.Position;
        if(!DeskInput.AtEdge(r,point,shareSide)){
            dwell=0;edgeReady=true;return;
        }
        if(!edgeReady || Win.Control.MouseButtons!=Win.MouseButtons.None || Win.Control.ModifierKeys!=Win.Keys.None || ++dwell<7)return;
        dwell=0;edgeReady=false;
        double fraction=shareSide<2?(point.Y-r.Top)/(double)Math.Max(1,r.Height-1):(point.X-r.Left)/(double)Math.Max(1,r.Width-1);
        int pos=(int)Math.Round(fraction*65535);
        StartPad(link,pos);
    }
    void StartPad(LanLink link,int pos){
        if(!link.Sender || link.Closed || !link.Approved || pad!=null)return;
        var r=Win.SystemInformation.VirtualScreen;
        parked=DeskInput.Entry(r,shareSide^1,pos,32);
        var host=new Window{Title="servertry · 跨屏控制",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Width=340,Height=90,Topmost=true,ShowInTaskbar=false,
            Background=ink,Foreground=inverse,Cursor=Cursors.None,ForceCursor=true};
        host.Content=new TextBlock{Text="正在控制 "+link.Peer.Name+"\nEsc 返回本机     F12 断开连接",FontSize=15,
            TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        host.PreviewKeyDown+=(s,e)=>ForwardKey(link,e,true);
        host.PreviewKeyUp+=(s,e)=>ForwardKey(link,e,false);
        host.PreviewMouseDown+=(s,e)=>ForwardButton(link,e,true);
        host.PreviewMouseUp+=(s,e)=>ForwardButton(link,e,false);
        host.PreviewMouseWheel+=(s,e)=>{if(host.IsActive)link.Send(4,e.Delta);e.Handled=true;};
        host.Deactivated+=delegate{if(pad==host)host.Dispatcher.BeginInvoke((Action)delegate{if(pad==host)ReturnHome();});};
        host.Closed+=delegate{if(pad==host){pad=null;link.Send(6);Win.Cursor.Position=parked;}};
        pad=host;host.Show();host.Activate();host.Focus();
        if(!host.IsActive || !Mouse.Capture(host)){ReturnHome();Txt("ShareInfo").Text="无法自动切换，请点击「进入对方桌面」。";return;}
        var c=host.PointToScreen(new Point(host.ActualWidth/2,host.ActualHeight/2));
        center=new P((int)c.X,(int)c.Y);
        Win.Cursor.Position=center;
        link.Send(1,shareSide,pos);
        host.PreviewMouseMove+=delegate{
            if(!host.IsActive || pad!=host || link.Closed)return;
            var at=Win.Cursor.Position;
            if(at==center)return;
            link.Send(2,at.X-center.X,at.Y-center.Y);Win.Cursor.Position=center;
        };
    }
    void ForwardButton(LanLink link,MouseButtonEventArgs e,bool down){
        if(pad==null || !pad.IsActive)return;
        var btn=e.ChangedButton;
        if(btn==MouseButton.Left || btn==MouseButton.Right || btn==MouseButton.Middle)
            link.Send(3,btn==MouseButton.Left?0:btn==MouseButton.Right?1:2,down?1:0);
        e.Handled=true;
    }
    void ForwardKey(LanLink link,KeyEventArgs e,bool down){
        if(pad==null || !pad.IsActive)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        e.Handled=true;
        if(key==Key.Escape){if(down)ReturnHome();return;}
        if(key==Key.F12){if(down)EndShare();return;}
        if(key==Key.Tab && (Keyboard.Modifiers&ModifierKeys.Alt)!=0){ReturnHome();return;}
        if(link.Peer.MouseOnly)return;
        link.Send(5,KeyInterop.VirtualKeyFromKey(key),down?1:0);
    }
    void ReturnHome(){
        var host=pad;
        if(host==null)return;
        pad=null;
        if(shareLink!=null)shareLink.Send(6);
        if(Mouse.Captured==host)Mouse.Capture(null);
        Win.Cursor.Position=parked;
        host.Close();
    }
    void ShowNotice(LanLink link){
        var stop=new Button{Content="正在接收 "+link.Peer.Name+" 的键鼠  ·  F12 断开",Background=ink,Foreground=inverse,FontSize=13};
        var area=SystemParameters.WorkArea;
        notice=new Window{Title="servertry · 接收键鼠",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            Width=330,Height=36,Left=area.Left+(area.Width-330)/2,Top=area.Top+5,Topmost=true,ShowActivated=false,
            ShowInTaskbar=false,Content=stop};
        stop.Click+=delegate{EndShare();};
        notice.Closed+=delegate{if(notice!=null)EndShare();};
        notice.Show();
    }
}
