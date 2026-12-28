using System;
using System.Windows;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

internal static class ThinkKeys {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint creation,uint attributes,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,uint ioctl,ref uint op,int input,out uint result,int output,out int returned,IntPtr overlapped);
    static uint Query(SafeFileHandle device,uint op){
        int bytes;uint value;
        if(!DeviceIoControl(device,0x83102144,ref op,4,out value,4,out bytes,IntPtr.Zero) || bytes!=4 || value==UInt32.MaxValue)
            throw new InvalidOperationException("未能读取键盘背光，请稍后刷新。");
        return value;
    }
    internal static int Level(uint cap,uint state){
        int n=(int)((state>>1)&32767);
        if((cap!=7 && cap!=5) || (state&0x10001)!=0x10001 || n>(cap>>1))return -1;
        return n;
    }
    internal static int Access(int target,out int max){
        max=-1;
        string vendor=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS","SystemManufacturer","") as string;
        if(!String.Equals(vendor,"LENOVO",StringComparison.OrdinalIgnoreCase))return -1;
        using(var h=CreateFileW(@"\\.\EnergyDrv",0x80000000,0,IntPtr.Zero,3,0x80,IntPtr.Zero)){
            if(h.IsInvalid)return -1;
            uint cap=Query(h,1);
            int now=Level(cap,Query(h,0x32));
            if(now<0)return -1;
            max=(int)(cap>>1);
            if(target==-1 || target==now)return now;
            if(target<0 || target>max)throw new ArgumentOutOfRangeException();
            // The four documented backlight levels only. No charging or thermal commands.
            Query(h,new uint[]{0x33,0x10033,0x20033,0x30033}[target]);
            Thread.Sleep(150);
            return Level(cap,Query(h,0x32));
        }
    }
}
internal sealed partial class OptionsForm {
    bool keyBusy;
    void InitKeyLight(){
        Btn("ReadKeys").Click+=delegate{ReadKeyLight(-1);};
        for(int i=0;i<=3;i++){
            int choice=i;
            Btn("KeyLevel"+i).Click+=delegate{ReadKeyLight(choice);};
        }
        Find<FrameworkElement>("KeyLevels").IsEnabled=false;
    }
    void ReadKeyLight(int target){
        if(keyBusy || !View.IsVisible)return;
        keyBusy=true;
        Btn("ReadKeys").IsEnabled=Find<FrameworkElement>("KeyLevels").IsEnabled=false;
        ThreadPool.QueueUserWorkItem(delegate{
            int max=-1,level=-1;
            string note="此设备未提供兼容的联想键盘背光接口。";
            try{
                level=ThinkKeys.Access(target,out max);
                if(level>=0)note=(target>=0 && target!=level?"未切换，当前为":"当前为")+new[]{"关闭","低亮","高亮","自动"}[level];
            }catch(Exception){note="未能确认键盘背光，请刷新。";}
            View.Dispatcher.BeginInvoke((Action)delegate{
                keyBusy=false;
                Btn("ReadKeys").IsEnabled=true;
                Find<FrameworkElement>("KeyLevels").IsEnabled=level>=0;
                for(int i=0;i<=3;i++){
                    var b=Btn("KeyLevel"+i);b.IsEnabled=i<=max;
                    MarkSelection(b,i==level);
                }
                Txt("KeyNote").Text=note;
            });
        });
    }
}