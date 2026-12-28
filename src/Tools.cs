using System;
using System.Windows.Forms;

internal sealed partial class RouteControl {
    bool brightness;
    internal Action<int> Adjust;
    internal bool Bind(bool enabled){
        if(enabled==brightness)return true;
        if(enabled){
            if(!RegisterHotKey(Handle,118,0x4007,(uint)Keys.Up))return false;
            if(!RegisterHotKey(Handle,119,0x4007,(uint)Keys.Down)){
                UnregisterHotKey(Handle,118);return false;
            }
        }else{
            UnregisterHotKey(Handle,118);UnregisterHotKey(Handle,119);
        }
        brightness=enabled;
        return true;
    }
}

internal sealed partial class TrayApp {
    LightService lights;
    int ticks;
    bool manualBlack,guarded;
    void InitTools(){
        lights=new LightService(a=>Post(delegate{a();}));
        lights.Changed=(lamps,layout,error)=>{if(options!=null)options.UpdateLights(lamps,layout,error);};
        lights.Failure=msg=>{if(options==null || (!options.AtHome && !options.ViewingScreens))tray.ShowBalloonTip(4000,"屏幕亮度",msg,ToolTipIcon.Info);};
        dispatch.Adjust=delta=>{if(route==null && releasedTest==null)lights.Set(null,delta,false,true);};
        ApplyTools();
    }
    bool Avoid(){
        return (lights.Options.BlockRdp && SystemInformation.TerminalServerSession) || RemoteRules.Running(lights.Options.Apps);
    }
    void ApplyTools(){
        guarded=Avoid();
        if(!dispatch.Bind(lights.Options.Hotkeys))
            Post(delegate{tray.ShowBalloonTip(5000,"亮度快捷键未启用","组合键已被占用，请检查其他程序。",ToolTipIcon.Warning);});
    }
    void AddPresets(){
        var levels=menu.MenuItems.Add("全部屏幕亮度");
        foreach(int value in new[]{20,40,70,100}){
            int n=value;
            levels.MenuItems.Add(n+"%",delegate{
                if(route==null && releasedTest==null)lights.Set(null,n,false,false);
            });
        }
        menu.Popup+=delegate{levels.Enabled=route==null && releasedTest==null;};
    }
    void CheckTools(){
        ticks++;
        if(route==null && releasedTest==null){
            bool avoid=Avoid();
            if(guarded!=avoid){guarded=avoid;ApplyRules();}
        }
        if(options!=null && (options.AtHome || options.ViewingScreens) && cover==null && ticks%(options.ViewingScreens?5:25)==0)lights.Refresh();
        lights.CheckClock(!guarded && route==null && releasedTest==null && testDelay==0);
    }
}
