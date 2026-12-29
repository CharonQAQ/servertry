using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("servertry")]
[assembly: AssemblyProduct("servertry")]
[assembly: AssemblyDescription("servertry · 屏幕亮度、纯黑遮罩与独立虚拟屏接管")]
[assembly: AssemblyVersion("7.5.0.0")]

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--display-worker"){Environment.ExitCode=RouteWorker.Run();return;}
        bool trayOnly = Array.Exists(args, s => s == "--tray");
        bool settings = Array.Exists(args, s => s == "--settings");
        if(args.Length==0)using(var k=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\ZhuangSi")){
            if(k==null || k.GetValue("IdleSeconds")==null)settings=true;
        }
        bool first;
        using (var configure = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\ZhuangSi_Settings_44dae909_15fc_480a_b190_47fbe9bafbc5"))
        using (var request = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\ZhuangSi_44dae909_15fc_480a_b190_47fbe9bafbc5", out first))
        {
            if (!first)
            {
                if (settings) configure.Set();
                else if (!trayOnly) request.Set();
                return;
            }
            Application.EnableVisualStyles();
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
            Application.SetCompatibleTextRenderingDefault(false);
            using (var app = new TrayApp(request, configure))
            {
                if (settings) configure.Set();
                else if (!trayOnly) request.Set();
                Application.Run(app);
            }
        }
    }
}

internal sealed class BlackScreen : Form
{
    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr cursor);

    internal BlackScreen()
    {
        Text = "servertry  ·  Esc 恢复";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        ShowInTaskbar = true;
        TopMost = true;
        SetStyle(ControlStyles.StandardDoubleClick, true);
        Bounds = SystemInformation.VirtualScreen;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = SystemInformation.VirtualScreen;
        Activate();
        SetCursor(IntPtr.Zero);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Close();
        else base.OnMouseDoubleClick(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_SETCURSOR = 0x20, WM_DISPLAYCHANGE = 0x7e, WM_DPICHANGED = 0x02e0;
        if (m.Msg == WM_SETCURSOR)
        {
            SetCursor(IntPtr.Zero);
            m.Result = new IntPtr(1);
            return;
        }
        base.WndProc(ref m);
        if ((m.Msg == WM_DISPLAYCHANGE || m.Msg == WM_DPICHANGED) && IsHandleCreated && !Disposing)
        {
            BeginInvoke((MethodInvoker)delegate {
                if (!IsDisposed) Bounds = SystemInformation.VirtualScreen;
            });
        }
    }
}
