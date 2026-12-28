using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;

internal sealed partial class OptionsForm {
    internal LightService LightsPanel;
    internal Action OnBlack, OnPause;
    internal bool AtHome {get{return Find<StackPanel>("HomePanel").Visibility==Visibility.Visible;}}
    void Show(string name,bool visible){
        Find<FrameworkElement>(name).Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    }
    void Navigate(bool light,bool config){
        Show("HomePanel",!config);Show("ConfigPanel",config);Show("Footer",config);
        Show("Home",config);Show("Gear",!config);Show("RefreshLights",!config);
        Show("LightPanel",light);Show("PhysicalPanel",false);Show("RoutePanel",false);
        Btn("LightTab").Background=light?Brushes.White:Brushes.Transparent;
        Btn("LightTab").Foreground=light?blue:muted;
        Find<ScrollViewer>("PageScroll").ScrollToTop();
        if(light){
            Btn("Inspect").Background=Btn("PhysicalTab").Background=Brushes.Transparent;
            Btn("Inspect").Foreground=Btn("PhysicalTab").Foreground=muted;
            Txt("RouteLabel").Text="亮度调整立即生效，以下选项保存后生效";
            Txt("Hint").Text="不更改电源或休眠设置";
        }
        if(light || !config){
            if(PageChanged!=null)PageChanged();
            if(!config && LightsPanel!=null)LightsPanel.Refresh();
        }
    }
    void InitDashboard(){
        var p=LightOptions.Load();
        Box("BlockRdp").IsChecked=p.BlockRdp; Input("Apps").Text=p.Apps;
        Box("Native").IsChecked=p.Native;Box("Ddc").IsChecked=p.Ddc;
        Box("Hotkeys").IsChecked=p.Hotkeys;Box("Schedule").IsChecked=p.Schedule;
        Input("DayLevel").Text=p.DayValue.ToString();Input("NightLevel").Text=p.NightValue.ToString();
        Input("DayTime").Text=LightOptions.Clock(p.Day);Input("NightTime").Text=LightOptions.Clock(p.Night);
        Box("Sync").IsChecked=Box("Link").IsChecked=p.Link;
        Box("Sync").Click+=delegate{Box("Link").IsChecked=Box("Sync").IsChecked;};
        Box("Link").Click+=delegate{Box("Sync").IsChecked=Box("Link").IsChecked;};
        Btn("Home").Click+=delegate{Navigate(false,false);};
        Btn("Gear").Click+=delegate{ShowPage(false);};
        Btn("HostNow").Click+=delegate{ShowPage(true);};
        Btn("LightSettings").Click+=delegate{Navigate(true,true);};
        Btn("LightTab").Click+=delegate{Navigate(true,true);};
        Btn("RefreshLights").Click+=delegate{if(LightsPanel!=null)LightsPanel.Refresh();};
        Btn("BlackNow").Click+=delegate{if(OnBlack!=null)OnBlack();};
        Btn("PauseNow").Click+=delegate{if(OnPause!=null)OnPause();};
        foreach(int value in new[]{20,40,70,100}){
            int n=value;
            var btn=new Button{Content=n+"%",Margin=new Thickness(3,0,3,0),Height=33,Padding=new Thickness(0),FontSize=13};
            btn.Click+=delegate{if(LightsPanel!=null)LightsPanel.Set(null,n,false,false);};
            Find<UniformGrid>("Scenes").Children.Add(btn);
        }
        Navigate(false,false);
    }
    LightOptions ReadLights(){
        var p=new LightOptions{Apps=Input("Apps").Text.Trim(),BlockRdp=Box("BlockRdp").IsChecked==true,
            Native=Box("Native").IsChecked==true,Ddc=Box("Ddc").IsChecked==true,
            Hotkeys=Box("Hotkeys").IsChecked==true,Schedule=Box("Schedule").IsChecked==true,
            Link=Box("Link").IsChecked==true,Day=LightOptions.Time(Input("DayTime").Text),Night=LightOptions.Time(Input("NightTime").Text)};
        if(p.Day<0 || p.Night<0 || p.Day==p.Night ||
            !int.TryParse(Input("DayLevel").Text,out p.DayValue) || !int.TryParse(Input("NightLevel").Text,out p.NightValue) ||
            p.DayValue<0 || p.DayValue>100 || p.NightValue<0 || p.NightValue>100){
            Navigate(true,true);
            MessageBox.Show(View,"请填入两个不同的 24 小时时间（如 08:00、20:00）和 0 到 100 的亮度。","调光计划");
            return null;
        }
        return p;
    }
    internal void QuickState(bool paused,int delay,bool server,bool enabled){
        Txt("IdleLine").Text=delay<0?"自动黑屏已关闭":"空闲 "+Preferences.Duration(delay)+(server?" 后接管":" 后黑屏");
        Btn("PauseNow").Content=paused?"恢复计时":"暂停计时";
        Btn("PauseNow").IsEnabled=enabled;
    }
    void LampControl(StackPanel rows,Lamp lamp,bool contrast){
        var cap=new DockPanel{Margin=new Thickness(0,12,0,1)};
        var percent=new TextBlock{FontSize=15,FontFamily=new FontFamily("Segoe UI"),FontWeight=FontWeights.SemiBold,Foreground=blue};
        DockPanel.SetDock(percent,Dock.Right);cap.Children.Add(percent);
        var driver=new TextBlock{Text=contrast?"":lamp.Driver,Foreground=muted,FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,12,0)};
        DockPanel.SetDock(driver,Dock.Right);cap.Children.Add(driver);
        string label=contrast?"对比度":lamp.Name;
        cap.Children.Add(new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=label});
        rows.Children.Add(cap);
        var slider=new Slider{Style=(Style)View.FindResource("LightSlider"),Minimum=0,Maximum=100,TickFrequency=1,
            IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,SmallChange=1,LargeChange=5,Cursor=System.Windows.Input.Cursors.Hand,
            Value=contrast?lamp.Contrast:lamp.Value};
        AutomationProperties.SetName(slider,lamp.Name+(contrast?"对比度":"亮度"));
        percent.Text=slider.Value+"%";
        slider.ValueChanged+=delegate{
            int n=(int)Math.Round(slider.Value);
            percent.Text=n+"%";
            if(LightsPanel!=null)LightsPanel.Set(!contrast&&Box("Sync").IsChecked==true?null:lamp.Id,n,contrast,false);
        };
        rows.Children.Add(slider);
    }
    internal void UpdateLights(List<Lamp> lamps,DisplayMap map,string error){
        var rows=Find<StackPanel>("LampRows");
        if(rows.IsMouseCaptureWithin)return;
        bool virtualOnly=map!=null && !map.Physical;
        Txt("ModeLabel").Text=map==null?"输出未知":virtualOnly?"虚拟输出":"当前输出";
        Txt("ScreenName").Text=map==null?"未连接":map.PanelOnly?"内置屏幕":map.OnlyVdd?"独立虚拟屏":
            map.Count>1?map.Count+" 块屏幕":virtualOnly?"虚拟显示器":"外接显示器";
        string size="";
        if(map!=null && map.Count>0){
            int i=map.Has("内屏")?Array.IndexOf(map.Kinds,"内屏"):0;
            size=map.DesktopSize(i);
            uint den=DisplayMap.Read(map.Paths,72*i+52);
            if(den!=0){
                double hz=DisplayMap.Read(map.Paths,72*i+48)/(double)den;
                if(hz>=1 && hz<1500)size+="   ·   "+Math.Round(hz)+" Hz";
            }
        }
        Txt("ScreenSize").Text=size==""?"暂未获取分辨率":size;
        rows.Children.Clear();
        foreach(var lamp in lamps){
            LampControl(rows,lamp,false);
            if(lamp.Contrast>=0)LampControl(rows,lamp,true);
        }
        Show("Sync",lamps.Count>1);
        var scenes=Find<UniformGrid>("Scenes");
        scenes.IsEnabled=lamps.Count>0;Show("Scenes",lamps.Count>0);
        foreach(Button btn in scenes.Children){
            bool match=lamps.Count!=0 && lamps.TrueForAll(l=>l.Value+"%"==(string)btn.Content);
            btn.Background=match?Tint("#D1F1E5"):soft;
            btn.Foreground=match?blue:muted;
        }
        string message=error!=""?error:lamps.Count>0?"":virtualOnly?"虚拟屏没有背光。恢复实体屏输出后可调节亮度。":
            "未找到可调屏幕。可在调光设置中启用外接屏控制。";
        Txt("LightMessage").Text=message;Show("LightMessage",message!="");
    }
}
