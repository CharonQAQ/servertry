using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

internal sealed partial class OptionsForm {
    readonly OperationPrefs preferences=OperationPrefs.Load();
    readonly Dictionary<string,TextBlock> taskLabels=new Dictionary<string,TextBlock>(StringComparer.OrdinalIgnoreCase);
    string address="";
    MonitorHistory history;
    void InitOperations(){
        Box("WarnLoad").IsChecked=preferences.WarnLoad;
        Box("WarnLink").IsChecked=preferences.WarnLink;
        Btn("CopyIP").Click+=delegate{
            if(address=="")return;
            try{Clipboard.SetText(address);Btn("CopyIP").Content="已复制";}
            catch(Exception){Btn("CopyIP").Content="复制失败";}
        };
        Btn("AddTask").Click+=delegate{
            if(preferences.Rules.Count>=8)return;
            var pick=new OpenFileDialog{Filter="本地应用程序 (*.exe)|*.exe",Title="选择要监测的应用",CheckFileExists=true};
            if(pick.ShowDialog(View)!=true)return;
            if(!WatchRule.Accept(pick.FileName)){
                MessageBox.Show(View,"请选择固定磁盘上的应用程序。不能选择 Windows 系统目录或 servertry 本身。","任务守护");return;
            }
            if(preferences.Rules.Any(r=>String.Equals(r.File,pick.FileName,StringComparison.OrdinalIgnoreCase))){
                MessageBox.Show(View,"此程序已在列表中。","任务守护");return;
            }
            preferences.Rules.Add(new WatchRule{File=pick.FileName});MakeTasks();MarkEdited();
        };
        Find<Canvas>("Chart").SizeChanged+=delegate{Plot();};
        MakeTasks();
    }
    void MakeTasks(){
        var rows=Find<StackPanel>("TaskRows");rows.Children.Clear();taskLabels.Clear();
        Show("TaskEmpty",preferences.Rules.Count==0);
        Btn("AddTask").IsEnabled=preferences.Rules.Count<8;
        foreach(var rule in preferences.Rules){
            var item=rule;
            rows.Children.Add(new Border{Style=(Style)View.FindResource("Divider")});
            var head=new DockPanel();
            var remove=new Button{Content="移除",FontSize=13,Height=30,ToolTip="保存后停止监测，程序继续运行"};
            remove.Click+=delegate{preferences.Rules.Remove(item);MakeTasks();MarkEdited();};
            DockPanel.SetDock(remove,Dock.Right);head.Children.Add(remove);
            var info=new StackPanel{Margin=new Thickness(0,0,7,0)};
            info.Children.Add(new TextBlock{Text=System.IO.Path.GetFileName(item.File),ToolTip=item.File,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold});
            var state=new TextBlock{Style=(Style)View.FindResource("Note"),Text="保存后开始监测",Margin=new Thickness(0,4,0,0)};
            info.Children.Add(state);taskLabels.Add(item.File,state);
            head.Children.Add(info);rows.Children.Add(head);
            var guard=new CheckBox{Content="异常退出后重启",IsChecked=item.Restart,Margin=new Thickness(0,10,0,0)};
            guard.Click+=delegate{item.Restart=guard.IsChecked==true;MarkEdited();};
            rows.Children.Add(guard);
        }
    }
    void SaveOperations(){
        preferences.WarnLoad=Box("WarnLoad").IsChecked==true;
        preferences.WarnLink=Box("WarnLink").IsChecked==true;
        preferences.Save();
    }
    void Plot(){
        var chart=Find<Canvas>("Chart");
        var line=Find<Polyline>("Trend");
        var points=new PointCollection();
        if(history!=null && history.Last!=null){
            foreach(var s in history.Samples.Where(s=>s.Cpu>=0))
                points.Add(new Point(Math.Max(0,chart.ActualWidth*(1-(history.Last.Stamp-s.Stamp).TotalSeconds/60.0)),2+(chart.ActualHeight-4)*(1-s.Cpu/100d)));
        }
        line.Points=points;
        Show("Sampling",points.Count<2);
    }
    internal void Present(MonitorHistory data,Dictionary<string,string> tasks,string avoidance){
        history=data;
        foreach(var pair in taskLabels){
            string message;
            if(tasks.TryGetValue(pair.Key,out message))pair.Value.Text=message;
        }
        var s=data.Last;if(s==null)return;
        Txt("Uptime").Text="已运行 "+s.Uptime;
        var values=new[]{s.Cpu,s.Ram,s.Disk};
        for(int i=0;i<values.Length;i++){
            Txt("Meter"+i).Text=Snapshot.Percent(values[i]);
            Find<Border>("Fill"+i).RenderTransform=new ScaleTransform(Math.Max(0,values[i])/100d,1);
        }
        Txt("SampleTime").Text=s.Stamp.ToString("HH:mm:ss")+"  更新";
        Txt("HealthTime").Text=s.Uptime;
        Txt("Power").Text=s.Power;
        Txt("LoadCPU").Text=Environment.ProcessorCount+" 个逻辑处理器  ·  "+Snapshot.Percent(s.Cpu);
        Txt("LoadRAM").Text=s.Memory;
        Txt("Volumes").Text=s.Volumes;
        Txt("Events").Text=data.Lines.Count>0?String.Join("\n",data.Lines):"暂无事件";
        Txt("Ip").Text=s.Ip==""?"—":s.Ip;
        if(s.Ip!=address)Btn("CopyIP").Content="复制 IP";
        address=s.Ip;Btn("CopyIP").IsEnabled=address!="";
        Txt("NetName").Text=s.NetName;Txt("Speed").Text=s.Speed;Txt("AvoidState").Text=avoidance;
        Txt("ServerStats").Text="处理器 "+Snapshot.Percent(s.Cpu)+"    ·    内存 "+Snapshot.Percent(s.Ram)+"    ·    系统盘 "+Snapshot.Percent(s.Disk)+"    ·    "+s.Power+"\n已运行 "+s.Uptime+"    ·    "+s.NetName+"    ·    守护列表 "+tasks.Count+" 项";
        if(Inspecting && tryingRoute){
            foreach(var item in tasks)Txt("ServerStats").Text+="\n"+System.IO.Path.GetFileName(item.Key)+"  ·  "+item.Value;
        }
        Plot();
    }
}