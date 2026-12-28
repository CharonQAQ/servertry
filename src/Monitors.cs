using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// A projection of active CCD source modes, including signed desktop coordinates.
internal sealed class DesktopRegion {
    internal Rect Bounds;
    internal string Label;
    internal static Rect Source(DisplayMap map,int i){
        if(map.DesktopSize(i)=="")return Rect.Empty;
        int offset=(int)DisplayMap.Read(map.Paths,i*72+12)*64;
        return new Rect(BitConverter.ToInt32(map.Modes,offset+28),BitConverter.ToInt32(map.Modes,offset+32),
            DisplayMap.Read(map.Modes,offset+16),DisplayMap.Read(map.Modes,offset+20));
    }
    internal static List<DesktopRegion> Build(DisplayMap map){
        var regions=new List<DesktopRegion>();
        if(map==null)return regions;
        for(int i=0;i<map.Count;i++){
            var bounds=Source(map,i);
            if(bounds.IsEmpty)continue;
            var clone=regions.FirstOrDefault(r=>r.Bounds==bounds);
            string label=Tag(i);
            if(clone!=null)clone.Label+=" / "+label;
            else regions.Add(new DesktopRegion{Bounds=bounds,Label=label});
        }
        return regions;
    }
    internal static string Tag(int index){
        return index<26?((char)('A'+index)).ToString():"S"+(index+1);
    }
}

internal sealed partial class OptionsForm {
    internal bool ViewingScreens {get{return Find<StackPanel>("LightPanel").Visibility==Visibility.Visible;}}
    List<DesktopRegion> desktopRegions=new List<DesktopRegion>();
    DisplayMap previousOutputs;
    RouteSession panelSession;
    string lastScreenKind="";
    int panelReading=-1;
    bool settingLevel;
    void InitScreens(){
        var slider=Find<Slider>("PanelSlider");
        slider.ValueChanged+=delegate{
            if(settingLevel || panelSession==null || !panelSession.CanSwitchPanel)return;
            int value=(int)Math.Round(slider.Value);
            if(panelSession.Output.Kind=="mirror"){
                if(LightsPanel!=null)LightsPanel.SetPanel(panelSession.Plan.Original.Keys[0],value);
                panelReading=value;
            }else panelSession.NextBrightness=value;
            UpdatePanelControls();
        };
        Btn("ClearLevel").Click+=delegate{
            if(panelSession!=null)panelSession.NextBrightness=-1;
            UpdatePanelControls();
        };
        Btn("TogglePanel").Click+=delegate{
            var session=panelSession;
            if(session==null || !session.CanSwitchPanel)return;
            bool enable=session.Output.Kind=="solo";
            string text=enable?"内屏将显示远程桌面的全部内容，远程画面可能短暂中断。开启内屏？":
                "内屏将停止输出，虚拟屏继续运行。可按住 1、2、3 再按 Esc 恢复本机显示。关闭内屏？";
            if(MessageBox.Show(View,text,"服务器模式",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes &&
                panelSession==session)session.RequestPanel(enable);
            UpdatePanelControls();
        };
        Find<Canvas>("DesktopMap").SizeChanged+=delegate{DrawMap();};
        Btn("ServerScreens").Click+=delegate{SelectPage("LightTab");};
        Btn("RefreshMap").Click+=delegate{if(LightsPanel!=null)LightsPanel.Refresh();};
        InitArrangement();
    }
    internal void UpdatePanelControls(){
        var s=panelSession;
        bool visible=s!=null && !s.Reconnect && !s.Trial && s.Plan.Original.PanelOnly && s.Switched;
        Show("PanelControl",visible);
        Show("ServerScreens",visible && !s.Cancelled);
        if(!visible)return;
        bool on=s.Output.Kind=="mirror";
        if(lastScreenKind!=s.Output.Kind){
            lastScreenKind=s.Output.Kind;
            if(LightsPanel!=null)LightsPanel.Refresh();
        }
        var slider=Find<Slider>("PanelSlider");
        Btn("TogglePanel").Content=s.SwitchingPanel?"切换中…":on?"关闭内屏":"开启内屏";
        Btn("TogglePanel").IsEnabled=s.CanSwitchPanel;
        slider.IsEnabled=s.CanSwitchPanel;
        int value=on?panelReading:s.NextBrightness;
        Txt("PanelLevel").Text=(on?"内屏亮度":"亮度预设")+(value>=0?"   "+value+"%":on?"":"   未设置");
        settingLevel=true;
        try{if(!slider.IsMouseCaptureWithin)slider.Value=value<0?(panelReading<0?50:panelReading):value;}
        finally{settingLevel=false;}
        Show("ClearLevel",!on && s.NextBrightness>=0);
        Txt("PanelNote").Text=s.PanelFailed?"切换未完成，请刷新核对显示状态。":
            s.SwitchingPanel?"正在核对输出，请稍候。":!s.CanSwitchPanel?"等待显示状态稳定或其他软件释放显示。":
            on?"内屏正在同步显示虚拟桌面，亮度调整立即生效。":
            "内屏已关闭。预设仅对本次接管有效，下次开启或恢复内屏时应用。";
    }
    void DrawMap(){
        var surface=Find<Canvas>("DesktopMap");
        surface.Children.Clear();
        if(surface.ActualWidth<36 || surface.ActualHeight<36 || desktopRegions.Count==0)return;
        Rect bounds=Rect.Empty;
        foreach(var d in desktopRegions)bounds.Union(d.Bounds);
        double scale=Math.Min((surface.ActualWidth-30)/bounds.Width,(surface.ActualHeight-30)/bounds.Height);
        var x=(surface.ActualWidth-bounds.Width*scale)/2;
        var y=(surface.ActualHeight-bounds.Height*scale)/2;
        foreach(var d in desktopRegions){
            var r=d.Bounds;
            double w=Math.Max(1,r.Width*scale-4),h=Math.Max(1,r.Height*scale-4);
            bool primary=r.X==0 && r.Y==0;
            var title=new TextBlock{Text=d.Label,FontWeight=FontWeights.SemiBold,FontSize=24};
            title.SetResourceReference(TextBlock.ForegroundProperty,primary?"Inverse":"Ink");
            var box=new Border{Width=w,Height=h,CornerRadius=new CornerRadius(7),
                BorderThickness=new Thickness(1),ToolTip=d.Label+"   ·   "+r.Width+" × "+r.Height,
                Child=new Viewbox{StretchDirection=StretchDirection.DownOnly,Child=title,Margin=new Thickness(4)}};
            box.SetResourceReference(Border.BackgroundProperty,primary?"Ink":"Surface");
            box.SetResourceReference(Border.BorderBrushProperty,primary?"Ink":"Edge");
            Canvas.SetLeft(box,x+(r.Left-bounds.Left)*scale+2);
            Canvas.SetTop(box,y+(r.Top-bounds.Top)*scale+2);
            BindTile(surface,box,d,scale);
            surface.Children.Add(box);
        }
    }
    static string ScreenTitle(DisplayMap map,int i){
        string kind=map.Kinds[i],name=map.Names[i];
        switch(kind){
            case "内屏":return "内置屏幕";
            case "VDD":return "独立虚拟屏";
            case "UU":return "UU 虚拟屏";
            case "实体屏":return name==kind?"外接显示器":name;
            default:return name==kind?"显示设备":name;
        }
    }
    static string ScreenFormat(DisplayMap map,int i){
        string size=map.DesktopSize(i);
        uint den=DisplayMap.Read(map.Paths,72*i+52);
        if(den!=0){
            double hz=DisplayMap.Read(map.Paths,72*i+48)/(double)den;
            if(hz>=1 && hz<1500)size+="   ·   "+Math.Round(hz)+" Hz";
        }
        return size;
    }
    void ListScreen(string text,bool mutedRow){
        var row=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,3),
            FontSize=14,FontWeight=mutedRow?FontWeights.Normal:FontWeights.SemiBold};
        row.SetResourceReference(TextBlock.ForegroundProperty,mutedRow?"Sub":"Ink");
        Find<StackPanel>("DisplayList").Children.Add(row);
    }
    void RenderScreens(DisplayMap map,string message){
        var list=Find<StackPanel>("DisplayList");
        list.Children.Clear();
        if(dragging || ConfirmingLayout)return;
        RefreshDraft(map);
        if(dirtyMap && CanEditMap){
            try{map=Arrangement.Position(draft,desktopRegions);}
            catch(InvalidOperationException){dirtyMap=false;selected=null;RefreshDraft(map);}
        }
        Show("DesktopMap",desktopRegions.Count!=0);
        DrawMap();
        bool missing=false;
        if(map!=null){
            for(int i=0;i<map.Count;i++){
                var bounds=DesktopRegion.Source(map,i);
                string mode=bounds.IsEmpty?"位置未知":ScreenFormat(map,i);
                if(bounds.IsEmpty)missing=true;
                if(!bounds.IsEmpty && bounds.X==0 && bounds.Y==0){
                    var home=desktopRegions.FirstOrDefault(r=>r.Bounds==bounds);
                    mode+=home!=null && home.Label.Contains("/")?"   ·   主屏复制组":"   ·   主屏";
                }
                ListScreen(DesktopRegion.Tag(i)+"     "+ScreenTitle(map,i)+"   ·   "+mode,false);
            }
            if(map.StandbyVdd && !map.Has("VDD"))ListScreen("—    独立虚拟屏   ·   待命，未占用桌面位置",true);
            if(tryingRoute && previousOutputs!=null)for(int i=0;i<previousOutputs.Count;i++){
                if(!map.Keys.Contains(previousOutputs.Keys[i]))
                    ListScreen("—    "+ScreenTitle(previousOutputs,i)+"   ·   未输出   ·   接管前 "+ScreenFormat(previousOutputs,i),true);
            }
        }
        Txt("MapNote").Text=map==null || map.Count==0?"未能读取活动显示器，请刷新。":
            missing?"部分屏幕暂时没有位置数据。":tryingRoute?"接管期间仅查看排布。恢复实体屏后可调整排列。":
            desktopRegions.Count<map.Count?"同一方框中的屏幕正在复制桌面。":
            map.Count>1?"按桌面实际位置显示，可在 Windows 中调整排列。":"当前只有一块屏幕输出。";
        SyncArrangement();
        Txt("DisplayMessage").Text=tryingRoute && map!=null && map.Physical?"接管期间暂停硬件调光。":message;
        if(panelSession!=null && !panelSession.Reconnect && panelSession.Plan.Original.PanelOnly)
            Txt("DisplayMessage").Text=message.StartsWith("虚拟屏")?"":message;
        Show("DisplayMessage",Txt("DisplayMessage").Text!="");
    }
}
