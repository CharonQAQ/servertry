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
    static readonly string[] panels={"HomePanel","HealthPanel","TasksPanel","RoutePanel","LightPanel","SharePanel","SchedulePanel","PhysicalPanel","RemotePanel","KeysPanel","GeneralPanel"};
    internal void SelectPage(string tab){
        if(!CanNavigate || ConfirmingLayout)return;
        StopPractice("测试已取消。");
        if(!openingLive){
            if(!tryingRoute && Inspecting && ReadServer()==0){Input("ServerMinutes").Focus();return;}
            if(Find<StackPanel>("PhysicalPanel").Visibility==Visibility.Visible && ReadTime()==0){Input("Minutes").Focus();return;}
        }
        for(int i=0;i<SettingsLayout.Pages.Length;i++){
            string name=SettingsLayout.Pages[i];
            Btn(name).FontWeight=name==tab?FontWeights.SemiBold:FontWeights.Normal;
            Show(panels[i],name==tab);
        }
        Show("ConfigPanel",tab!="Home");
        Show("ServerHealth",tab=="Inspect" && tryingRoute);
        UpdateFooter();
        if(tab=="LightTab")ReadKeyLight(-1);
        if(tab=="ShareTab")RefreshShare();else if(!Sharing)EndShare();
        Show("RouteLabel",tab=="Inspect");
        if(tab=="PhysicalTab" && !tryingRoute)RouteLabel();
        Txt("PageTitle").Text=Btn(tab).Content.ToString();
        Find<ScrollViewer>("PageScroll").ScrollToTop();
        if(tab=="Inspect" && !tryingRoute && !openingLive)ScanRoute(null);
        if((tab=="Home" || tab=="LightTab") && LightsPanel!=null)LightsPanel.Refresh();
        if(PageChanged!=null && !openingLive && !tryingRoute)PageChanged();
    }
    void UpdateFooter(){
        Show("Footer",tryingRoute || unsaved || (!AtHome && Find<StackPanel>("SharePanel").Visibility!=Visibility.Visible && Find<StackPanel>("HealthPanel").Visibility!=Visibility.Visible));
        if(tryingRoute)return;
        Txt("Hint").Text=Inspecting?"按住 1 + 2 + 3，再按 Esc 退出":AtHome?"亮度和计时操作立即生效":
            Find<StackPanel>("PhysicalPanel").Visibility==Visibility.Visible?"按 Esc 或双击左键恢复画面":"更改设置后请保存";
    }
    bool unsaved;
    void MarkEdited(){unsaved=true;Show("Footer",true);}
    void InitDashboard(){
        InitScreens();
        var p=LightOptions.Load();
        Box("BlockRdp").IsChecked=p.BlockRdp; Input("Apps").Text=p.Apps;
        Box("Native").IsChecked=p.Native;Box("Ddc").IsChecked=p.Ddc;
        Box("Hotkeys").IsChecked=p.Hotkeys;Box("Schedule").IsChecked=p.Schedule;
        Input("DayLevel").Text=p.DayValue.ToString();Input("NightLevel").Text=p.NightValue.ToString();
        Input("DayTime").Text=LightOptions.Clock(p.Day);Input("NightTime").Text=LightOptions.Clock(p.Night);
        Box("Sync").IsChecked=Box("Link").IsChecked=p.Link;
        Box("Sync").Click+=delegate{Box("Link").IsChecked=Box("Sync").IsChecked;};
        Box("Link").Click+=delegate{Box("Sync").IsChecked=Box("Link").IsChecked;};
        foreach(string id in SettingsLayout.Pages){
            if(id=="Inspect" || id=="PhysicalTab")continue;
            string target=id;
            Btn(id).Click+=delegate{SelectPage(target);};
        }
        Btn("HostNow").Click+=delegate{ShowPage(true);};
        Btn("LightSettings").Click+=delegate{SelectPage("LightTab");};
        Btn("RefreshLights").Click+=delegate{if(LightsPanel!=null)LightsPanel.Refresh();};
        Btn("BlackNow").Click+=delegate{if(!tryingRoute && OnBlack!=null)OnBlack();};
        Btn("PauseNow").Click+=delegate{if(!tryingRoute && OnPause!=null)OnPause();};
        foreach(int value in new[]{20,40,70,100}){
            int n=value;
            var btn=new Button{Content=n+"%",Margin=new Thickness(4,0,4,0),Height=32,Padding=new Thickness(0),FontSize=13};
            btn.Click+=delegate{if(!tryingRoute && LightsPanel!=null)LightsPanel.Set(null,n,false,false);};
            Find<UniformGrid>("Scenes").Children.Add(btn);
        }
        SelectPage("Home");
        View.AddHandler(CheckBox.ClickEvent,new RoutedEventHandler(delegate(object sender,RoutedEventArgs e){
            if(e.OriginalSource is CheckBox)MarkEdited();
        }));
        View.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler(delegate{MarkEdited();}));
    }
    LightOptions ReadLights(){
        var p=new LightOptions{Apps=Input("Apps").Text.Trim(),BlockRdp=Box("BlockRdp").IsChecked==true,
            Native=Box("Native").IsChecked==true,Ddc=Box("Ddc").IsChecked==true,
            Hotkeys=Box("Hotkeys").IsChecked==true,Schedule=Box("Schedule").IsChecked==true,
            Link=Box("Link").IsChecked==true,Day=LightOptions.Time(Input("DayTime").Text),Night=LightOptions.Time(Input("NightTime").Text)};
        if(p.Day<0 || p.Night<0 || p.Day==p.Night ||
            !int.TryParse(Input("DayLevel").Text,out p.DayValue) || !int.TryParse(Input("NightLevel").Text,out p.NightValue) ||
            p.DayValue<0 || p.DayValue>100 || p.NightValue<0 || p.NightValue>100){
            SelectPage("ScheduleTab");
            MessageBox.Show(View,"请填入两个不同的 24 小时时间（如 08:00、20:00）和 0 到 100 的亮度。","调光计划");
            return null;
        }
        return p;
    }
    internal void QuickState(bool paused,int delay,bool server,bool enabled){
        Txt("IdleLine").Text=tryingRoute?"接管期间暂停自动黑屏":delay<0?"自动黑屏已关闭":"空闲 "+Preferences.Duration(delay)+(server?" 后接管":" 后黑屏");
        Btn("PauseNow").Content=paused?"恢复计时":"暂停计时";
        Btn("PauseNow").IsEnabled=enabled && !tryingRoute;
    }
    void LampControl(StackPanel rows,Lamp lamp,bool contrast){
        var cap=new DockPanel{Margin=new Thickness(0,12,0,1)};
        var percent=new TextBlock{FontSize=15,FontFamily=new FontFamily("Segoe UI"),FontWeight=FontWeights.SemiBold};
        percent.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        DockPanel.SetDock(percent,Dock.Right);cap.Children.Add(percent);
        var driver=new TextBlock{Text=contrast?"":lamp.Driver,FontSize=13,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,12,0)};
        driver.SetResourceReference(TextBlock.ForegroundProperty,"Sub");
        DockPanel.SetDock(driver,Dock.Right);cap.Children.Add(driver);
        string label=contrast?"对比度":lamp.BuiltIn && rows.Name=="LampRows"?"亮度":lamp.Name+" 亮度";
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
            if(!tryingRoute && LightsPanel!=null)LightsPanel.Set(!contrast&&Box("Sync").IsChecked==true?null:lamp.Id,n,contrast,false);
        };
        rows.Children.Add(slider);
    }
    internal void UpdateLights(List<Lamp> lamps,DisplayMap map,string error){
        var rows=Find<StackPanel>("LampRows");
        var controls=Find<StackPanel>("DisplaySliders");
        if(rows.IsMouseCaptureWithin || controls.IsMouseCaptureWithin)return;
        bool virtualOnly=map!=null && !map.Physical;
        Txt("ScreenName").Text=map==null?"未连接":map.PanelOnly?"内置屏幕":map.OnlyVdd?"独立虚拟屏":
            map.Count>1?map.Count+" 块屏幕":virtualOnly?"虚拟显示器":"外接显示器";
        string size="";
        if(map!=null && map.Count>0){
            int i=map.Has("内屏")?Array.IndexOf(map.Kinds,"内屏"):0;
            size=ScreenFormat(map,i);
        }
        Txt("ScreenSize").Text=size==""?"暂未获取分辨率":size;
        foreach(var lamp in lamps)if(lamp.BuiltIn)panelReading=lamp.Value;
        UpdatePanelControls();
        foreach(var target in new[]{rows,controls}){
            target.Children.Clear();
            foreach(var lamp in lamps){
                if(target==controls && lamp.BuiltIn && panelSession!=null && !panelSession.Reconnect && panelSession.Plan.Original.PanelOnly)continue;
                LampControl(target,lamp,false);
                if(lamp.Contrast>=0)LampControl(target,lamp,true);
            }
        }
        Show("Sync",lamps.Count>1);
        var scenes=Find<UniformGrid>("Scenes");
        scenes.IsEnabled=!tryingRoute && lamps.Count>0;Show("Scenes",lamps.Count>0);
        foreach(Button btn in scenes.Children){
            bool match=lamps.Count!=0 && lamps.TrueForAll(l=>l.Value+"%"==(string)btn.Content);
            btn.SetResourceReference(Control.BackgroundProperty,match?"Tile":"Surface");
            btn.SetResourceReference(Control.ForegroundProperty,match?"Ink":"Sub");
            btn.SetResourceReference(Control.BorderBrushProperty,match?"Ink":"Edge");
        }
        string message=error!=""?error:lamps.Count>0?"":virtualOnly?"虚拟屏没有背光。恢复实体屏输出后可调节亮度。":
            "未找到可调屏幕。可在显示器设置中启用外接屏控制。";
        if(map!=null && map.Has("实体屏") && !lamps.Exists(l=>!l.BuiltIn) && error=="")
            message="外接屏没有亮度读数。请检查显示器菜单中的 DDC/CI，并在下方启用外接屏控制后保存。";
        RenderScreens(map,message);
        Txt("LightMessage").Text=message;Show("LightMessage",message!="");
    }
}
