using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class DashboardCheck {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
    static void Click(OptionsForm f,string name){f.Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void TestService(){
        int a=30,b=80,contrast=50,count=0;string error=null;
        var map=FakeApi.Map("内屏");
        using(var signal=new System.Threading.AutoResetEvent(false)){
            var service=new LightService(action=>action(),()=>map,(options,current)=>new List<Lamp>{
                new Lamp{Id="a",Value=a,Write=(v,c)=>{count++;a=v;}},
                new Lamp{Id="b",Value=b,Contrast=contrast,Write=(v,c)=>{count++;if(c)contrast=v;else b=v;}}
            });
            service.Changed=(lamps,current,msg)=>{error=msg;signal.Set();};
            Action wait=()=>Check(signal.WaitOne(4000) && error=="","light queue "+error);
            var p=new LightOptions{Schedule=true};
            service.Configure(p);wait();Check(count==0,"initial scan has no writes");
            service.Set("a",85,false,false);service.Set("a",13,false,false);wait();
            Check(count==1 && a==13 && b==80,"coalesced per-screen writes");
            service.Set(null,5,false,true);service.Set(null,5,false,true);wait();
            Check(a==23 && b==90,"relative shortcuts");
            service.Set("b",20,true,false);wait();Check(contrast==20 && b==90,"independent contrast");
            service.CheckClock(false,p.Day);service.CheckClock(false,p.Night);
            Check(!signal.WaitOne(800) && count==4,"blocked schedule");
            service.CheckClock(true,p.Day);wait();Check(a==85 && b==85,"linked schedule");
            service.CheckClock(true,p.Night);wait();Check(a==25 && b==25,"night preset");
            service.Close();
        }
        Console.WriteLine("PASS simulated paired writes, contrast, manual dimming and scheduled changes");
    }
    [STAThread] static int Main(string[] args){
      try{
        TestService();
        var p=new LightOptions();
        Check(!p.Daytime(479)&&p.Daytime(480)&&!p.Daytime(1200),"daily boundaries");
        p.Day=1310;p.Night=326;
        Check(p.Daytime(0)&&p.Daytime(1310)&&!p.Daytime(326),"across midnight");
        Check(LightOptions.Time("23:59")==1439 && LightOptions.Time("24:00")==-1 && LightOptions.Time("07:88")==-1,"time validation");
        Check(LightOptions.Names("Test One.exe, test one； Demo.exe").Length==2,"names");
        int written=-1;
        var lamp=new Lamp{Id="A",Name="内置屏幕",Value=100,Driver="Twinkle Tray",Write=(v,c)=>written=v};
        lamp.Set(103,false);Check(written==100,"clamp");written=-1;
        var parsed=Lights.ParseTwinkle("\x1b[36mMonitorNum:\x1b[0m 0\n\x1b[36mMonitorID:\x1b[0m X&1\nName: ABC\nType: wmi\nBrightness: 89\nMonitorNum: 1\nMonitorID: VDD\nName: VDD by MTT\nBrightness: 50\nType: none\n").ToList();
        Check(parsed.Count==1 && parsed[0].Value==89,"TT filter");
        Check(Lights.Read(p,FakeApi.Map("VDD")).Count==0,"virtual screen ignored");
        var f=new OptionsForm(60,true,true,true,false,System.Drawing.SystemIcons.Application);
        var layout=(SettingsLayout)typeof(OptionsForm).GetField("layout",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
        var root=(Grid)f.View.Content;
        f.QuickState(true,60,false,true);f.Display("计时已暂停",false,false,false);
        bool black=false,pause=false;f.OnBlack=()=>black=true;f.OnPause=()=>pause=true;
        Click(f,"BlackNow");Click(f,"PauseNow");Check(black&&pause,"home commands");
        for(int j=0;j<4;j++){
          Click(f,"Home");
          Check(f.AtHome && !f.Inspecting,"home");
          var map=FakeApi.Map(j==2?"VDD":"内屏");
          DisplayMap.Put(map.Paths,48,165);DisplayMap.Put(map.Paths,52,1);
          var lamps=new List<Lamp>();
          if(j!=2)lamps.Add(lamp);
          if(j==3)lamps.Add(new Lamp{Name="External",Id="B",Value=30,Contrast=50,Driver="DDC/CI"});
          f.UpdateLights(lamps,map,"");Check(f.Find<StackPanel>("LampRows").Children.Count==(j==3?6:j==2?0:2),"slider count");
          if(j==1)Click(f,"LightSettings");
          foreach(double w in new[]{1828,425,340,290}){
            layout.Arrange(w,900);
            double width=f.View.Width-8;var sz=new Size(width,848);
            for(int i=0;i<2;i++){
              root.InvalidateMeasure();root.Measure(sz);
              root.Arrange(new Rect(new Size(width,Math.Min(sz.Height,root.DesiredSize.Height))));root.UpdateLayout();
            }
            foreach(string name in j==1?new[]{"DayLevel","Ddc","Save","Home"}:new[]{"BlackNow","HostNow","PauseNow","Gear","LightSettings"}){
              var e=f.Find<FrameworkElement>(name);
              var r=e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
              Check(r.Width>10 && r.Right<=width+1 && r.Left>=-1,name+" clipped "+r);
            }
            if(w==1828){
              var img=new RenderTargetBitmap((int)width,(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
              img.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
              using(var s=File.Create("bin/home-"+j+".png"))png.Save(s);
            }
          }
        }
        Check(written==-1,"refresh must not write");
        Console.WriteLine("PASS 16 dashboard layouts, virtual-only state, clock, presets and parsing");
        if(args.Contains("--probe")){
            var actual=new DisplayApi().Query(false);
            foreach(bool native in new[]{false,true}){
                var found=Lights.Read(new LightOptions{Native=native},actual);
                Console.WriteLine("Read-only probe: "+actual.Count+" outputs, "+found.Count+" controls");
                foreach(var light in found)Console.WriteLine(light.Driver+" "+light.Value+"%");
            }
        }
        return 0;
      }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
