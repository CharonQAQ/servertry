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
    Check(!f.Find<Button>("GeneralTab").IsEnabled && !f.Find<Button>("Save").IsEnabled,"short tests stay locked");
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
    f.TrialEnded(null,"已退出");
    Check(exit.Visibility==Visibility.Collapsed && f.Find<Button>("Save").Visibility==Visibility.Visible && f.Find<Button>("Save").IsEnabled,"normal controls restored");
    var manual=new RouteSession(plan,false,false,false);
    try{
        for(int n=0;n<40 && !manual.Switched;n++){
            if(manual.Poll(out code))throw new Exception("mock route stopped");
            Thread.Sleep(75);
        }
        Check(manual.Switched,"mock unlimited session started");
        var g=new OptionsForm(60,true,true,true,false,System.Drawing.SystemIcons.Application);
        bool switched=manual.Switched;
        manual.Switched=false;
        g.LiveRoute(manual,false);
        Check(!g.Find<Button>("TasksTab").IsEnabled && !g.Find<Button>("Save").IsEnabled,"locked until worker reports takeover");
        manual.Switched=switched;
        g.LiveRoute(manual,false);
        var save=g.Find<Button>("Save");
        var leave=g.Find<Button>("ExitRoute");
        var panel=(Grid)g.View.Content;
        var layout=(SettingsLayout)typeof(OptionsForm).GetField("layout",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(g);
        Check(g.Inspecting && !g.Find<StackPanel>("RoutePanel").IsEnabled && !g.Find<Button>("StartRoute").IsEnabled,"display changes locked during takeover");
        Check(!g.Find<Button>("Test").IsEnabled && !g.Find<Button>("Practice").IsEnabled && !g.Find<Button>("BlackNow").IsEnabled && !g.Find<Button>("PauseNow").IsEnabled,"unsafe actions unavailable");
        foreach(int width in new[]{380,506,735,996}){
            layout.Arrange(width,716);
            var bounds=new Size(width-16,700);
            foreach(string id in SettingsLayout.Pages){
                var button=g.Find<Button>(id);
                Check(button.IsEnabled,"navigation enabled "+id+" "+width);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                g.LiveRoute(manual,true);
                Check(g.Find<TextBlock>("PageTitle").Text==button.Content.ToString() &&
                    (g.Find<Border>("ServerHealth").Visibility==Visibility.Visible)==(id=="Inspect"),"stay on "+id);
                panel.Measure(bounds);panel.Arrange(new Rect(bounds));panel.UpdateLayout();
                var left=leave.TransformToAncestor(panel).TransformBounds(new Rect(leave.RenderSize));
                var right=save.TransformToAncestor(panel).TransformBounds(new Rect(save.RenderSize));
                Check(g.Find<Border>("Footer").Visibility==Visibility.Visible && leave.IsEnabled && save.IsEnabled &&
                    leave.Visibility==Visibility.Visible && save.Visibility==Visibility.Visible &&
                    left.X>=0 && left.Width>80 && left.Right<right.Left && right.Width>80 && right.Right<=bounds.Width+1 &&
                    right.Bottom<=701 && left.Bottom<=701,"exit and save in bounds "+id+" "+width+" "+left+" "+right);
            }
            if(manual.Poll(out code))throw new Exception("mock session lost");
        }
        var edit=new OptionsForm(60,true,true,true,false,System.Drawing.SystemIcons.Application);
        edit.LiveRoute(manual,false);
        edit.SelectPage("PhysicalTab");
        int writes=0;
        edit.Persist=(light,minutes)=>{writes++;if(minutes!=0 || edit.Seconds!=180)throw new Exception("unexpected settings");};
        edit.Find<TextBox>("Minutes").Text="3";
        edit.Find<TextBox>("ServerMinutes").Text=""; // locked and must not override the stored policy
        edit.Find<Button>("Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(writes==1 && edit.Saved && !manual.Poll(out code) && !manual.Cancelled,"save ordinary settings without changing server policy or stopping session");
        var gesture=new ExitChord();
        gesture.Step(1,false);
        if(gesture.Step(1,true)){manual.Reason="manual";manual.Stop();}
        g.LiveRoute(manual,false);
        Check(!leave.IsEnabled && !save.IsEnabled && !g.Find<Button>("Home").IsEnabled,"locked during recovery");
        Check(manual.Cancelled && manual.Child.WaitForExit(4000) && manual.Poll(out code) && code==15,"digit row chord stops simulated unlimited session");
        g.TrialEnded(null,"已退出");
        Check(!g.RouteActive && !g.Inspecting && save.IsEnabled && g.Find<Button>("Practice").IsEnabled &&
            leave.Visibility==Visibility.Collapsed && g.Find<Button>("Home").IsEnabled,"recover on a different settings page");
    }finally{if(!manual.Cancelled)manual.Stop();}
    return 0;
   }catch(Exception ex){Console.WriteLine(ex);return 1;}
 }
}
