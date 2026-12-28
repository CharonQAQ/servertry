using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using System.Windows.Input;

// Observe only the configured key states. No input hook or key history.
internal sealed class ExitChord {
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);
    static bool Down(int key){return GetAsyncKeyState(key)<0;}
    internal static bool ShareStopPressed(){return Down(0x7B);}
    static bool All(int first){return Down(first) && Down(first+1) && Down(first+2);}
    int ready;
    internal bool Sample(){
        int held=(All(0x31)?1:0)|(All(0x61)?2:0);
        return Step(held,Down(0x1B));
    }
    // Bits identify complete trios on the number row and numeric keypad.
    internal bool Step(int held,bool esc){
        bool fire=esc && (ready & held)!=0;
        ready=esc?0:held;
        return fire;
    }
}

internal sealed partial class TrayApp {
    System.Threading.Timer chordTimer;
    void StartChord(RouteSession owner){
        StopChord();
        var chord=new ExitChord();
        int sampling=0;
        chordTimer=new System.Threading.Timer(delegate{
            if(stopping || Interlocked.Exchange(ref sampling,1)!=0)return;
            try{
                if(chord.Sample())Post(delegate{
                    if(!stopping && route==owner && !owner.Cancelled)EndServer();
                });
            }finally{Interlocked.Exchange(ref sampling,0);}
        },null,0,15);
    }
    void StopChord(){
        if(chordTimer!=null){chordTimer.Dispose();chordTimer=null;}
    }
}

internal sealed partial class OptionsForm {
    readonly DispatcherTimer practiceTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
    ExitChord practice;
    DateTime practiceUntil;
    void InitPractice(){
        Btn("Practice").Click+=delegate{
            if(practice!=null){StopPractice("测试已取消。");return;}
            if(tryingRoute || testing)return;
            practice=new ExitChord();
            practiceUntil=DateTime.UtcNow.AddSeconds(15);
            Btn("Practice").Content="取消测试";
            Txt("PracticeResult").Text="15 秒内按住 1、2、3，再按 Esc。只检测按键，不会切屏。";
            practiceTimer.Start();
        };
        practiceTimer.Tick+=delegate{
            if(practice==null)return;
            if(!View.IsActive || tryingRoute || testing){StopPractice("测试已取消。");return;}
            if(practice.Sample()){StopPractice("识别成功。服务器模式下，这组按键会请求恢复显示。");return;}
            if(DateTime.UtcNow>=practiceUntil)StopPractice("未检测到组合键。可换用数字小键盘或备用快捷键。");
        };
        View.PreviewKeyDown+=(s,e)=>{
            if(practice!=null && e.Key==Key.Escape)e.Handled=true;
        };
        View.Deactivated+=delegate{StopPractice("测试已取消。");};
        View.Closed+=delegate{practiceTimer.Stop();practice=null;};
    }
    void StopPractice(string text){
        if(practice==null)return;
        practiceTimer.Stop();practice=null;
        Btn("Practice").Content="测试按键";
        Txt("PracticeResult").Text=text;
    }
}