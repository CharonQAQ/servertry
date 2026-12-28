using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

internal sealed partial class OptionsForm {
    const string DisplayPrefs=@"Software\ZhuangSi\Appearance";
    static readonly string[] tokens={"Base","Surface","Ink","Sub","Tile","Hair","Edge","Inverse","Hover","Press"};
    static readonly string[] lightPalette={"F7F7F7","FFFFFF","151515","606060","EFEFEF","E5E5E5","D6D6D6","FFFFFF","10000000","24000000"};
    static readonly string[] darkPalette={"101010","191919","F4F4F4","B2B2B2","292929","313131","464646","101010","18FFFFFF","28FFFFFF"};
    int theme;
    bool? dark;
    Brush ColorOf(string name){return (Brush)View.Resources[name];}
    Brush ink{get{return ColorOf("Ink");}}
    Brush muted{get{return ColorOf("Sub");}}
    Brush soft{get{return ColorOf("Surface");}}
    Brush inverse{get{return ColorOf("Inverse");}}
    void InitAppearance(){
        for(int i=0;i<3;i++){
            int choice=i;
            Btn("Theme"+i).Click+=delegate{
                try{
                    using(var key=Registry.CurrentUser.CreateSubKey(DisplayPrefs))key.SetValue("Mode",choice);
                    SetTheme(choice);
                }catch(Exception e){MessageBox.Show(View,e.Message,"无法保存外观");}
            };
        }
        int mode=0;
        try{mode=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\"+DisplayPrefs,"Mode",0));}catch(Exception){}
        SetTheme(mode);
    }
    internal void PollTheme(){if(theme==0)SetTheme(0);}
    internal void SetTheme(int choice){
        int mode=choice==1||choice==2?choice:0;
        bool night=mode==2;
        if(mode==0)try{
            night=Object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0);
        }catch(Exception){}
        if(dark==night && theme==mode)return;
        dark=night;theme=mode;
        for(int i=0;i<tokens.Length;i++){
            var color=(Color)ColorConverter.ConvertFromString("#"+(night?darkPalette:lightPalette)[i]);
            var brush=View.Resources[tokens[i]] as SolidColorBrush;
            if(brush==null || brush.IsFrozen)View.Resources[tokens[i]]=new SolidColorBrush(color);
            else brush.Color=color;
        }
        Txt("ThemeName").Text=new[]{"跟随系统","浅色","深色"}[theme];
        for(int i=0;i<3;i++){
            var b=Btn("Theme"+i);
            b.Background=theme==i?soft:Brushes.Transparent;
            b.Foreground=theme==i?ink:muted;
            b.BorderBrush=theme==i?ColorOf("Edge"):Brushes.Transparent;
            b.ToolTip=new[]{"跟随系统","浅色","深色"}[i]+(theme==i?" · 当前":"");
        }
    }
}