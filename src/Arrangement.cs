using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections.Generic;

internal static class Arrangement {
    internal static bool Same(DisplayMap a,DisplayMap b){
        if(a==null || b==null || a.Layout!=b.Layout || !a.Physical || a.Has("UU"))return false;
        for(int i=0;i<a.Count;i++){
            int j=Array.IndexOf(b.Keys,a.Keys[i]);
            if(j<0 || a.Names[i]!=b.Names[j] || a.DesktopSize(i)=="" ||
                DesktopRegion.Source(a,i)!=DesktopRegion.Source(b,j))return false;
        }
        return true;
    }
    static bool Adjacent(Rect r,Rect t){
        return ((r.Right==t.Left || r.Left==t.Right) && r.Bottom>t.Top && r.Top<t.Bottom) ||
               ((r.Bottom==t.Top || r.Top==t.Bottom) && r.Right>t.Left && r.Left<t.Right);
    }
    internal static bool Valid(IList<Rect> rr){
        if(rr.Count==0)return false;
        for(int i=0;i<rr.Count;i++){
            if(rr[i].IsEmpty || rr[i].Width<=0 || rr[i].Height<=0)return false;
            for(int j=0;j<i;j++){
                var overlap=Rect.Intersect(rr[i],rr[j]);
                if(!overlap.IsEmpty && overlap.Width>0 && overlap.Height>0)return false;
            }
        }
        var found=new HashSet<int>{0};
        for(int n=0;n<rr.Count;n++)
            for(int i=0;i<rr.Count;i++)if(!found.Contains(i) && found.Any(j=>Adjacent(rr[i],rr[j])))found.Add(i);
        return found.Count==rr.Count;
    }
    internal static Rect Place(IList<Rect> regions,int index,Point dest){
        Rect best=regions[index];double distance=Double.PositiveInfinity;
        var rr=regions.ToArray();
        double w=best.Width,h=best.Height;
        Action<double,double> attempt=(x,y)=>{
            rr[index]=new Rect(x,y,w,h);
            double cost=(rr[index].TopLeft-dest).LengthSquared;
            if(cost<distance && Valid(rr)){distance=cost;best=rr[index];}
        };
        for(int i=0;i<rr.Length;i++)if(i!=index){
            var r=rr[i];
            double y=Math.Round(Math.Max(r.Top-h+1,Math.Min(r.Bottom-1,dest.Y)));
            double x=Math.Round(Math.Max(r.Left-w+1,Math.Min(r.Right-1,dest.X)));
            foreach(var anchor in new[]{r.Top,r.Bottom-h,(r.Top+r.Bottom-h)/2})if(Math.Abs(y-anchor)<h*.06)y=Math.Round(anchor);
            foreach(var anchor in new[]{r.Left,r.Right-w,(r.Left+r.Right-w)/2})if(Math.Abs(x-anchor)<w*.06)x=Math.Round(anchor);
            foreach(double v in new[]{y,r.Top,r.Bottom-h}){attempt(r.Left-w,v);attempt(r.Right,v);}
            foreach(double v in new[]{x,r.Left,r.Right-w}){attempt(v,r.Top-h);attempt(v,r.Bottom);}
        }
        return best;
    }
    internal static DisplayMap Position(DisplayMap map,List<DesktopRegion> regions){
        var original=DesktopRegion.Build(map);
        if(original.Count!=regions.Count || !Valid(regions.Select(r=>r.Bounds).ToArray()) ||
            regions.Count(r=>r.Bounds.TopLeft==new Point())!=1)throw new InvalidOperationException("请让屏幕边缘相接，且不要重叠。");
        var copy=new DisplayMap{Paths=(byte[])map.Paths.Clone(),Modes=(byte[])map.Modes.Clone(),Names=map.Names,Kinds=map.Kinds,Keys=map.Keys};
        for(int i=0;i<map.Count;i++){
            var source=DesktopRegion.Source(map,i);
            int index=original.FindIndex(d=>d.Bounds==source);
            if(index<0 || regions[index].Bounds.Size!=source.Size)throw new InvalidOperationException("没有完整的屏幕位置数据。");
            var r=regions[index].Bounds;
            int o=checked((int)DisplayMap.Read(map.Paths,72*i+12)*64);
            DisplayMap.Put(copy.Modes,o+28,unchecked((uint)(int)r.X));
            DisplayMap.Put(copy.Modes,o+32,unchecked((uint)(int)r.Y));
        }
        return copy;
    }
    internal static DisplayMap Extend(DisplayMap map,DisplayMap all){
        if(!map.PanelOnly)throw new InvalidOperationException("仅支持从内屏单独输出时扩展虚拟屏。");
        for(int i=0;i<all.Count;i++){
            if(all.Kinds[i]!="VDD" || DisplayMap.Read(all.Paths,i*72+60)==0)continue;
            var target=all.Select(i).WithPanelSize(map);
            if(target==null)break;
            var combined=new DisplayMap{Paths=map.Paths.Concat(target.Paths).ToArray(),Modes=map.Modes.Concat(target.Modes).ToArray(),
                Keys=map.Keys.Concat(target.Keys).ToArray(),Names=map.Names.Concat(target.Names).ToArray(),Kinds=new[]{"内屏","VDD"}};
            DisplayMap.Put(combined.Paths,84,(uint)map.Modes.Length/64);
            DisplayMap.Put(combined.Modes,map.Modes.Length+28,(uint)DesktopRegion.Source(map,0).Width);
            return combined;
        }
        throw new InvalidOperationException("没有可用的独立虚拟屏，请刷新。");
    }
    internal static string Preview(DisplayApi api,DisplayMap before,DisplayMap requested,Func<bool> confirm){
        if(api.Blocked() || before.Has("UU") || !before.Physical || !requested.Physical || requested.Has("UU") ||
           !before.SameSnapshot(api.Query(false)) || api.Config(before,false,false)!=0 || api.Config(requested,false,false)!=0 ||
           !before.SameSnapshot(api.Query(false)) || api.Blocked())return "布局有变化或验证失败，未应用。";
        if(api.Config(requested,true,false)!=0)return "Windows 未接受排布，未保存。";
        bool saved=false;
        try{
            DisplayMap current=api.Query(false);
            if(Same(requested,current) && !api.Blocked() && confirm() && !api.Blocked() &&
               Same(requested,api.Query(false)) && api.SaveLayout(current)==0)saved=true;
        }finally{
            if(!saved){
                var check=api.Query(false);
                if(!api.Blocked() && check.Layout==requested.Layout && !check.Has("UU") &&
                    api.Config(before,false,false)==0 && check.SameSnapshot(api.Query(false)) && !api.Blocked())
                    api.Config(before,true,false);
            }
        }
        var final=api.Query(false);
        return saved && Same(requested,final)?"已保存排布。":Same(before,final)?"已恢复原排布。":"显示状态已变化，请核对当前输出。";
    }
}
internal sealed partial class OptionsForm {
    DisplayMap baseline, draft;
    DesktopRegion selected;
    bool dragging,dirtyMap;
    internal bool ConfirmingLayout {get;private set;}
    bool CanEditMap {get{return !tryingRoute && !testing && !ConfirmingLayout && baseline!=null && baseline.Physical &&
        !baseline.Has("UU") && draft!=null && !draft.Kinds.Contains("其他") && desktopRegions.Any(r=>r.Bounds.TopLeft==new Point()) && Enumerable.Range(0,draft.Count).All(i=>draft.DesktopSize(i)!="");}}
    void RefreshDraft(DisplayMap map){
        if(ConfirmingLayout || dragging)return;
        if((dirtyMap || selected!=null) && baseline!=null && baseline.SameSnapshot(map))return;
        baseline=draft=map;selected=null;dirtyMap=false;
        desktopRegions=DesktopRegion.Build(map);
    }
    void InitArrangement(){
        Btn("ResetMap").Click+=delegate{ResetArrangement();};
        Btn("PrimaryScreen").Click+=delegate{
            if(selected==null || !CanEditMap)return;
            Normalize(selected);dirtyMap=true;RedrawDraft();
        };
        Btn("ShowVdd").Click+=delegate{
            if(!CanEditMap)return;
            try{
                if(draft.PanelOnly)draft=baseline.Has("VDD")?baseline:Arrangement.Extend(baseline,arrangementApi.Query(true));
                else draft=baseline.PanelOnly?baseline:baseline.ActiveOutput(Array.IndexOf(baseline.Kinds,"内屏"),true);
                desktopRegions=DesktopRegion.Build(draft);selected=null;dirtyMap=draft!=baseline;
                RedrawDraft();
            }catch(Exception ex){Txt("MapNote").Text=ex.Message;}
        };
        Btn("ArrangeScreens").Click+=delegate{
            if(!CanEditMap || !dirtyMap)return;
            if(!desktopRegions.Any(d=>d.Bounds.TopLeft==new Point()))return;
            string outcome;
            try{
                var request=Arrangement.Position(draft,desktopRegions);
                ConfirmingLayout=true;
                outcome=Arrangement.Preview(arrangementApi,baseline,request,ConfirmMap);
            }catch(Exception){outcome="无法确认当前排布，请刷新后重试。";}
            finally{ConfirmingLayout=false;}
            ResetArrangement();
            if(LightsPanel!=null)LightsPanel.Refresh();
            Txt("MapNote").Text=outcome;
        };
    }
    void ResetArrangement(){
        dirtyMap=false;selected=null;draft=baseline;
        desktopRegions=DesktopRegion.Build(baseline);
        if(baseline!=null)RenderScreens(baseline,Txt("LightMessage").Text);
        else {DrawMap();SyncArrangement();}
    }
    void Normalize(DesktopRegion primary){
        var delta=primary.Bounds.TopLeft;
        foreach(var d in desktopRegions)d.Bounds.Offset(-delta.X,-delta.Y);
    }
    void RedrawDraft(){
        try{RenderDraft();}
        catch(InvalidOperationException ex){ResetArrangement();Txt("MapNote").Text=ex.Message;}
    }
    void RenderDraft(){
        if(!dirtyMap){ResetArrangement();return;}
        var preview=Arrangement.Position(draft,desktopRegions);
        var list=Find<StackPanel>("DisplayList");
        list.Children.Clear();
        for(int i=0;i<preview.Count;i++){
            var r=DesktopRegion.Source(preview,i);
            ListScreen(DesktopRegion.Tag(i)+"     "+ScreenTitle(preview,i)+"   ·   "+ScreenFormat(preview,i)+(r.TopLeft==new Point()?"   ·   主屏":"")+"   ·   预览",false);
        }
        DrawMap();SyncArrangement();
    }
    void SyncArrangement(){
        bool edit=CanEditMap;
        Show("MapActions",edit && (draft.Count>1 || draft.StandbyVdd || dirtyMap));
        bool vdd=edit && ((draft.PanelOnly && (draft.StandbyVdd || baseline.Has("VDD"))) ||
            draft.Count==2 && draft.Has("内屏") && draft.Has("VDD"));
        Show("ShowVdd",vdd);
        if(vdd)Btn("ShowVdd").Content=draft.PanelOnly?"扩展虚拟屏":"停用虚拟屏";
        Show("PrimaryScreen",edit && desktopRegions.Count>1);
        Show("ResetMap",dirtyMap);
        Btn("PrimaryScreen").IsEnabled=selected!=null && selected.Bounds.TopLeft!=new Point();
        Btn("ArrangeScreens").IsEnabled=edit && dirtyMap;
        if(!edit)return;
        Txt("MapNote").Text=dirtyMap?"排布预览 · 点「应用排布」试用 15 秒，确认后保存。":
          desktopRegions.Count>1?"拖动方框调整位置，松开自动吸附。选中一块屏幕后可设为主屏。":
          vdd?"虚拟屏可先加入预览。进入服务器模式前请先停用扩展。":"接入扩展屏后，可直接拖动方框排列。";
    }
    void BindTile(Canvas canvas,Border box,DesktopRegion item,double scale){
        if(!CanEditMap || desktopRegions.Count<2)return;
        if(item==selected){box.BorderThickness=new Thickness(3);box.SetResourceReference(Border.BorderBrushProperty,"Sub");}
        box.Cursor=Cursors.SizeAll;
        Point start=new Point();double x=0,y=0;
        box.MouseLeftButtonDown+=(s,e)=>{
            if(!CanEditMap)return;
            start=e.GetPosition(canvas);x=Canvas.GetLeft(box);y=Canvas.GetTop(box);
            selected=item;dragging=box.CaptureMouse();Panel.SetZIndex(box,2);box.Opacity=.75;e.Handled=true;
        };
        box.MouseMove+=(s,e)=>{
            if(!dragging || !box.IsMouseCaptured)return;
            var delta=e.GetPosition(canvas)-start;
            Canvas.SetLeft(box,x+delta.X);Canvas.SetTop(box,y+delta.Y);
        };
        box.LostMouseCapture+=delegate{if(dragging){dragging=false;DrawMap();}};
        box.MouseLeftButtonUp+=(s,e)=>{
            if(!dragging || !box.IsMouseCaptured)return;
            Vector delta=e.GetPosition(canvas)-start;
            dragging=false;box.ReleaseMouseCapture();
            if(delta.Length>3 && CanEditMap){
                var primary=desktopRegions.First(r=>r.Bounds.TopLeft==new Point());
                item.Bounds=Arrangement.Place(desktopRegions.Select(r=>r.Bounds).ToArray(),desktopRegions.IndexOf(item),item.Bounds.TopLeft+delta/scale);
                Normalize(primary);dirtyMap=true;
            }
            RedrawDraft();e.Handled=true;
        };
    }
    bool ConfirmMap(){
        var dialog=new Window{Title="保留显示器排布",Owner=View,Width=350,Height=166,Topmost=true,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=soft,Foreground=ink};
        var stack=new StackPanel{Margin=new Thickness(18)};
        var question=new TextBlock{FontSize=16,Margin=new Thickness(0,0,0,18)};
        var buttons=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        var keep=new Button{Content="保留排布",Height=34,Margin=new Thickness(0,0,6,0)};
        var back=new Button{Content="恢复原排布",IsCancel=true,Height=34};
        keep.Click+=delegate{dialog.DialogResult=true;};
        buttons.Children.Add(keep);buttons.Children.Add(back);stack.Children.Add(question);stack.Children.Add(buttons);dialog.Content=stack;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var clock=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(200)};
        Action tick=delegate{
            int left=15-(int)watch.Elapsed.TotalSeconds;
            question.Text="保留新排布？"+left+" 秒后自动恢复";
            if(left<=0)dialog.Close();
        };
        clock.Tick+=delegate{tick();};tick();clock.Start();
        try{return dialog.ShowDialog()==true && watch.Elapsed.TotalSeconds<15;}finally{clock.Stop();}
    }
}
