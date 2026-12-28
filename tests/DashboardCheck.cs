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
            var target=new LightService(action=>action(),()=>map,(options,current)=>new List<Lamp>{
                new Lamp{Id="panel",BuiltIn=true,Value=a,Write=(v,c)=>{count++;a=v;}},
                new Lamp{Id="external",Value=b,Write=(v,c)=>{count++;b=v;}}
            });
            target.Changed=(lamps,current,msg)=>{error=msg;signal.Set();};
            int before=count;
            target.SetPanel("内屏1",38);wait();
            Check(count==before+1 && a==38 && b==25,"live panel control avoids other screens");
            map=FakeApi.Map("VDD");
            target.SetPanel("内屏1",62);
            Check(signal.WaitOne(4000) && count==before+1 && error!="","no write when panel is disconnected");
            map=FakeApi.Map("内屏");map.Keys[0]="other";
            target.SetPanel("内屏1",62);
            Check(signal.WaitOne(4000) && count==before+1 && error!="","reject a replaced screen");
            target.Close();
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
        var lamp=new Lamp{Id="A",Name="内置屏幕",BuiltIn=true,Value=100,Driver="Twinkle Tray",Write=(v,c)=>written=v};
        lamp.Set(103,false);Check(written==100,"clamp");written=-1;
        var parsed=Lights.ParseTwinkle("\x1b[36mMonitorNum:\x1b[0m 0\n\x1b[36mMonitorID:\x1b[0m X&1\nName: ABC\nType: wmi\nBrightness: 89\nMonitorNum: 1\nMonitorID: VDD\nName: VDD by MTT\nBrightness: 50\nType: none\n").ToList();
        Check(parsed.Count==1 && parsed[0].Value==89,"TT filter");
        Check(Lights.Read(p,FakeApi.Map("VDD")).Count==0,"virtual screen ignored");
        var regions=DesktopRegion.Build(FakeApi.Triple());
        Check(regions.Count==2 && regions[0].Label=="A / B" && regions[1].Bounds.Left==3200,"clone and extended desktop");
        var extended=FakeApi.Triple();
        extended.Names=(string[])extended.Names.Clone();
        extended.Kinds[2]="实体屏";extended.Names[2]="Studio Display";
        DisplayMap.Put(extended.Modes,220,unchecked((uint)-1920));DisplayMap.Put(extended.Modes,224,unchecked((uint)-240));
        DisplayMap.Put(extended.Modes,208,1920);DisplayMap.Put(extended.Modes,212,1080);
        Check(DesktopRegion.Source(extended,2)==new Rect(-1920,-240,1920,1080),"signed external position");
        var f=new OptionsForm(60,true,true,true,false,System.Drawing.SystemIcons.Application);
        var layout=(SettingsLayout)typeof(OptionsForm).GetField("layout",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
        var root=(Grid)f.View.Content;
        f.QuickState(true,60,false,true);f.Display("计时已暂停",false,false,false);
        var history=new MonitorHistory();
        history.Add(new Snapshot{Cpu=24,Ram=46,Disk=61,Uptime="3 天 6 小时 28 分"},new OperationPrefs());
        f.Present(history,new Dictionary<string,string>(),"未触发");
        bool black=false,pause=false;f.OnBlack=()=>black=true;f.OnPause=()=>pause=true;
        Click(f,"BlackNow");Click(f,"PauseNow");Check(black&&pause,"home commands");
        for(int sample=0;sample<8;sample++){
          int j=sample%4; f.SetTheme(sample<4?1:2);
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
            double width=f.View.Width;var sz=new Size(width,f.View.Height);
            for(int i=0;i<2;i++){
              root.InvalidateMeasure();root.Measure(sz);
              root.Arrange(new Rect(new Size(width,sz.Height)));root.UpdateLayout();
            }
            foreach(string name in j==1?new[]{"Link","Ddc","Save","Home"}:new[]{"BlackNow","HostNow","PauseNow","Home","LightSettings"}){
              var e=f.Find<FrameworkElement>(name);
              var r=e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
              Check(r.Width>10 && r.Right<=width+1 && r.Left>=-1,name+" clipped "+r);
            }
            if(j==0 && w==1828){
              var buttons=f.Find<System.Windows.Controls.Primitives.UniformGrid>("Scenes");
              var btn=(Button)buttons.Children[3];
              var cap=(DockPanel)f.Find<StackPanel>("LampRows").Children[0];
              var percent=(TextBlock)cap.Children[0];
              foreach(int mode in new[]{1,2,sample<4?1:2}){
                f.SetTheme(mode);root.UpdateLayout();
                Check(btn.Foreground.ToString()==f.View.Resources["Ink"].ToString() &&
                    percent.Foreground.ToString()==f.View.Resources["Ink"].ToString() &&
                    ((Button)buttons.Children[0]).Background.ToString()==f.View.Resources["Surface"].ToString(),"instant theme switch");
              }
            }
            if(w==1828){
              var img=new RenderTargetBitmap((int)width,(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
              img.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
              using(var s=File.Create("bin/home-"+sample+".png"))png.Save(s);
            }
          }
        }
        f.SetTheme(1);
        f.SelectPage("LightTab");
        f.UpdateLights(new List<Lamp>{lamp,new Lamp{Id="B",Name="Studio Display",Value=37,Driver="DDC/CI"}},extended,"");
        layout.Arrange(1096,806);
        var screenSize=new Size(f.View.Width,f.View.Height);
        root.Measure(screenSize);root.Arrange(new Rect(screenSize));root.UpdateLayout();
        Check(f.Find<Canvas>("DesktopMap").Children.Count==2 && f.Find<StackPanel>("DisplayList").Children.Count==3,"correct tile and display counts");
        Check(f.Find<StackPanel>("DisplaySliders").Children.Count==4 && !f.Find<Button>("ArrangeScreens").IsEnabled && (string)f.Find<Button>("ArrangeScreens").Content=="应用排布","ordinary sliders and native arrangement await an edit");
        var preview=new RenderTargetBitmap((int)screenSize.Width,(int)screenSize.Height,96,96,PixelFormats.Pbgra32);
        preview.Render(root);var pngMap=new PngBitmapEncoder();pngMap.Frames.Add(BitmapFrame.Create(preview));
        using(var stream=File.Create("bin/screens.png"))pngMap.Save(stream);
        Check(written==-1,"refresh must not write");
        Console.WriteLine("PASS 32 dashboard layouts, virtual-only state, clock, presets and parsing");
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
