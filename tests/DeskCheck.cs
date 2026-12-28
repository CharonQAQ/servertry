using System;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Linq;
class DeskCheck {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 sealed class DisplayStub:FakeApi {
    internal override int SaveLayout(DisplayMap map){if(!current.SameSnapshot(map))return 87;saves++;return 0;}
 }
 static void Screens(){
    var source=FakeApi.Map("内屏");
    var vdd=Arrangement.Extend(source,FakeApi.Map("VDD"));
    var regions=DesktopRegion.Build(vdd);var raw=regions.Select(d=>d.Bounds).ToArray();
    Check(regions.Count==2 && raw[1].Left==3200 && source.PanelOnly,"preview adds virtual screen without touching original");
    var rr=Arrangement.Place(raw,1,new Point(-3170,-40));
    Check(rr.Left==-3200 && rr.Top==0,"drag and snap left");
    var bottom=Arrangement.Place(raw,1,new Point(0,2050));
    Check(bottom.Top==2000 && bottom.Left==0,"drag below panel");
    regions[1].Bounds=rr;
    var desired=Arrangement.Position(vdd,regions);
    Check(DesktopRegion.Source(desired,1).X==-3200 && DesktopRegion.Source(vdd,1).X==3200,"only draft coordinates change");
    var mainRegions=DesktopRegion.Build(desired);
    foreach(var region in mainRegions)region.Bounds.Offset(3200,0);
    var changed=Arrangement.Position(desired,mainRegions);
    Check(DesktopRegion.Source(changed,1).X==0 && DesktopRegion.Source(changed,0).X==3200,"change primary keeping signed relative locations");
    var api=new DisplayStub{current=vdd};
    Arrangement.Preview(api,vdd,desired,()=>false);
    Check(api.writes==2 && api.saves==0 && api.current.SameSnapshot(vdd),"reject or timeout restores prior layout");
    Arrangement.Preview(api,vdd,desired,()=>true);
    Check(api.saves==1 && api.current.SameSnapshot(desired),"consent saves exact displayed arrangement");
    var current=api.current;
    var prev=api.writes;api.remote=true;
    Arrangement.Preview(api,desired,vdd,()=>true);
    Check(api.writes==prev && api.current==current,"no writes during remote takeover");
    api.remote=false;api.current=source;
    Arrangement.Preview(api,vdd,desired,()=>true);
    Check(api.writes==prev,"stale layout cannot apply");
    api.current=vdd;
    Arrangement.Preview(api,vdd,desired,delegate{api.current=FakeApi.Triple();return false;});
    Check(api.current.Count==3 && api.writes==prev+1,"rollback respects other display owners");
    Check(!Arrangement.Valid(new[]{rr,rr}) && !Arrangement.Valid(new[]{rr,new Rect(500,5,70,70)}),"reject overlap and gap");
    Check(ThinkKeys.Level(7,0x10007)==3 && ThinkKeys.Level(5,0x10005)==2 && ThinkKeys.Level(5,0x10007)<0 && ThinkKeys.Level(7,7)<0,"Lenovo keyboard status decoding");
    var f=new OptionsForm(60,true,false,false,false,System.Drawing.SystemIcons.Application);
    f.SelectPage("LightTab");
    source.StandbyVdd=true;
    f.UpdateLights(new List<Lamp>(),source,"");
    f.Find<Button>("ShowVdd").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Check(f.Find<Button>("ArrangeScreens").IsEnabled && f.Find<StackPanel>("DisplayList").Children.Count==2,"virtual extension preview in the window");
    f.Find<Button>("ResetMap").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Check(!f.Find<Button>("ArrangeScreens").IsEnabled && f.Find<StackPanel>("DisplayList").Children.Count==2 && ((TextBlock)f.Find<StackPanel>("DisplayList").Children[1]).Text.Contains("待命"),"discard preview returns virtual display to standby");
    f.UpdateLights(new List<Lamp>(),vdd,"");
    f.Find<Button>("ShowVdd").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    // The stub has no target timing: removing the virtual screen is only allowed with a resolved target.
    Check(!f.Find<Button>("ArrangeScreens").IsEnabled,"incomplete timing prevents display write");
 }
 static void Links(){
    var local=IPAddress.Parse("192.168.1.13");var mask=IPAddress.Parse("255.255.255.0");
    Check(Nearby.SameLan(IPAddress.Parse("192.168.1.50"),local,mask) && !Nearby.SameLan(IPAddress.Parse("192.168.2.50"),local,mask) &&
        !Nearby.SameLan(local,local,mask),"local discovery only");
    Check(LanPeer.Decode(new byte[]{1,2,3},local)==null && !LanLink.Valid(false,5,123,1) && !LanLink.Valid(true,5,65,1) &&
        !LanLink.Valid(false,2,9999,1),"ignore malformed discovery, emergency key and wrong-direction input");
    var rect=new System.Drawing.Rectangle(-100,0,500,500);
    for(int i=0;i<4;i++)Check(DeskInput.AtEdge(rect,DeskInput.Entry(rect,i,33000,0),i^1),"entry edge "+i);
    using(var server=LanTls.NewIdentity())using(var client=LanTls.NewIdentity()){
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        var address=IPAddress.Loopback;
        var peer=LanPeer.Decode(Encoding.ASCII.GetBytes("servertry/1|"+LanTls.Pin(server)+"|"+port+"|test"),address);
        Check(peer!=null && peer.Fresh,"discover service packet");
        var consent=new ManualResetEventSlim();var ready=new CountdownEvent(2);var sent=new ManualResetEventSlim();var back=new ManualResetEventSlim();
        int events=0;string a="",b="";
        using(var sender=new LanLink(new TcpClient(),peer,true)){
            sender.Start(client,(l,msg)=>{if(msg=="ready")ready.Signal();else if(msg.StartsWith("verify"))a=msg;},
                (l,t,x,y)=>{if(t==7)back.Set();});
            using(var receiver=new LanLink(listener.AcceptTcpClient(),new LanPeer{Address=address,Pin=LanTls.Pin(client)},false)){
                listener.Stop();
                receiver.Start(server,(l,msg)=>{if(msg=="ready")ready.Signal();else if(msg.StartsWith("verify")){b=msg;consent.Set();}},
                    (l,t,x,y)=>{events++;if(t==5 && x==65 && y==0){sent.Set();l.Send(7);}});
                Check(consent.Wait(6000) && SpinWait.SpinUntil(()=>a!="",1500) && a==b,"mutual TLS, same connection identity");
                sender.Send(1,1,24000);Thread.Sleep(120);
                Check(events==0 && !sender.Approved && !receiver.Approved,"zero input before consent");
                receiver.Allow();Check(ready.Wait(4000),"both ends approved");
                sender.Send(1,1,24000);sender.Send(2,120,70);sender.Send(3,0,1);sender.Send(3,0,0);sender.Send(4,-120);sender.Send(5,65,1);sender.Send(5,65,0);
                Check(sent.Wait(3500) && events==7 && back.Wait(3500),"loopback mouse, keyboard and return, simulated receiver");
                receiver.Dispose();Check(SpinWait.SpinUntil(()=>sender.Closed,3500),"disconnect closes sender");
            }
        }
    }
 }
 [STAThread] static int Main(){
    try{Screens();Links();return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}
 }
}
