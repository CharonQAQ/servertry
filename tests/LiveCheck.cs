using System;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class LiveCheck{
 static void Check(bool ok,string what){if(!ok)throw new Exception(what); Console.WriteLine("PASS "+what);}
 [STAThread] static int Main(string[] args){
   if(args.Length==1 && args[0]=="--display-worker")return RouteWorker.Run();
   try{
    AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
    var chord=new ExitChord();
    Check(!chord.Step(0,true) && !chord.Step(1,true) && !chord.Step(1,true),"Esc alone or held first cannot exit");
    Check(!chord.Step(1,false) && !chord.Step(0,true),"released digits do not exit");
    Check(!chord.Step(1,false) && !chord.Step(2,true),"trios cannot switch between keyboards");
    Check(!chord.Step(2,false) && chord.Step(2,true) && !chord.Step(2,true),"numpad chord fires once");
    var plan=DisplayPlan.Inspect(new FakeApi());
    var f=new OptionsForm(60,true,true,true,false,System.Drawing.SystemIcons.Application);
    var root=(Grid)f.View.Content;
    var session=new RouteSession(plan,false,true,true);
    int code;
    for(int k=0;k<30&&session.Output.Kind!="solo";k++){
      if(session.Poll(out code))throw new Exception("worker failed");Thread.Sleep(100);
    }
    session.Poll(out code);
    Check(session.Output.Kind=="solo" && session.Switched,"worker reports VDD");
    f.LiveRoute(session,false);
    var exit=f.Find<Button>("ExitRoute");
    Check(exit.Visibility==Visibility.Visible && exit.IsEnabled && f.Find<Button>("Save").Visibility==Visibility.Collapsed,"exit available independently of disabled controls");
    Check(f.Find<TextBlock>("Routes").Text.Contains("3200") && f.Find<TextBlock>("RouteState").Text.Contains("仅独立虚拟屏"),"live state and actual resolution");
    var size=new Size(490,700);
    ((SettingsLayout)typeof(OptionsForm).GetField("layout",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(f)).Arrange(506,716);
    for(int pass=0;pass<2;pass++){
     if(pass==1){
       session.Output=OutputState.From(plan,FakeApi.Triple());f.LiveRoute(session,true);
       Check(f.Find<TextBlock>("RouteState").Text.Contains("实体屏") && f.Find<TextBlock>("Reason").Text.Contains("不关闭"),"warning when panel and UU appear");
     }
     root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
     var rect=exit.TransformToAncestor(root).TransformBounds(new Rect(exit.RenderSize));
     Check(rect.X>=0 && rect.Right<=491 && rect.Bottom<=701 && rect.Width>80,"visible exit button");
    }
    bool called=false;f.OnExitRoute=delegate{called=true;session.Stop();};
    exit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Check(called && session.Cancelled,"exit control invokes stop");
    Check(session.Child.WaitForExit(4000)&&session.Poll(out code)&&code==15,"worker cancelled safely");
    var manual=new RouteSession(plan,false,false,false);
    try{
        for(int n=0;n<40 && !manual.Switched;n++){
            if(manual.Poll(out code))throw new Exception("mock route stopped");
            Thread.Sleep(75);
        }
        Check(manual.Switched,"mock unlimited session started");
        var gesture=new ExitChord();
        gesture.Step(1,false);
        if(gesture.Step(1,true)){manual.Reason="manual";manual.Stop();}
        Check(manual.Cancelled && manual.Child.WaitForExit(4000) && manual.Poll(out code) && code==15,"digit row chord stops simulated unlimited session");
    }finally{if(!manual.Cancelled)manual.Stop();}
    f.TrialEnded(null,"已退出");
    Check(exit.Visibility==Visibility.Collapsed && f.Find<Button>("Save").Visibility==Visibility.Visible && f.Find<Button>("Save").IsEnabled,"normal controls restored");
    return 0;
   }catch(Exception ex){Console.WriteLine(ex);return 1;}
 }
}
