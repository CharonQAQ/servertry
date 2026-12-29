using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Verify {
    static void Assert(bool result,string label) {
        Console.WriteLine("{0} {1}",result ? "OK" : "FAIL",label);
        if (!result) throw new Exception(label);
    }
    [STAThread] static void Main(string[] args) {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); var asm=Assembly.LoadFile(System.IO.Path.GetFullPath(args[0]));
        var form=asm.GetType("BlackScreen");
        Assert(asm.GetName().Name=="servertry" && asm.GetCustomAttribute<AssemblyProductAttribute>().Product=="servertry","product name");
        int imports=0;
        foreach(var t in asm.GetTypes()){
            foreach(var method in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)){
                var dll = (DllImportAttribute)Attribute.GetCustomAttribute(method,typeof(DllImportAttribute));
                if (dll==null) continue;
                Assert(dll.Value=="kernel32.dll" && Array.IndexOf(new[]{"GetSystemTimes","GetTickCount64","GlobalMemoryStatusEx","CreateFileW","DeviceIoControl"},dll.EntryPoint)>=0 || dll.Value=="dxva2.dll" && Array.IndexOf(new[]{"GetNumberOfPhysicalMonitorsFromHMONITOR","GetPhysicalMonitorsFromHMONITOR","DestroyPhysicalMonitors","GetMonitorBrightness","SetMonitorBrightness","GetMonitorContrast","SetMonitorContrast"},dll.EntryPoint)>=0 || dll.Value=="shcore.dll" && dll.EntryPoint=="GetDpiForMonitor" || dll.Value=="user32.dll" && (dll.EntryPoint=="DisplayConfigSetDeviceInfo" || dll.EntryPoint=="SendInput" || dll.EntryPoint=="GetAsyncKeyState" || dll.EntryPoint=="MonitorFromPoint" || dll.EntryPoint=="GetWindowRect" || dll.EntryPoint=="SetWindowPos" || dll.EntryPoint=="GetDisplayConfigBufferSizes" || dll.EntryPoint=="QueryDisplayConfig" || dll.EntryPoint=="DisplayConfigGetDeviceInfo" || dll.EntryPoint=="SetDisplayConfig" || dll.EntryPoint=="RegisterHotKey" || dll.EntryPoint=="UnregisterHotKey" || dll.EntryPoint=="SetCursor" || dll.EntryPoint=="GetLastInputInfo" || dll.EntryPoint=="ShowWindow" || dll.EntryPoint=="FindWindowExW" || dll.EntryPoint=="IsWindowVisible" || dll.EntryPoint=="GetWindowThreadProcessId"), "native import: "+dll.EntryPoint);
                ++imports;
            }
        }
        Assert(imports==31,"no other native APIs");
        var flags=BindingFlags.NonPublic | BindingFlags.Instance;
        using(var f=(Form)Activator.CreateInstance(form,true)){
            Assert(f.Text.StartsWith("servertry"),"title");
            object[] query={Message.Create(f.Handle,0x11,IntPtr.Zero,IntPtr.Zero)};
            form.GetMethod("WndProc",flags).Invoke(f,query);
            Assert(((Message)query[0]).Result!=IntPtr.Zero,"window accepts simulated Windows shutdown query");
        }
        using(var f=(Form)Activator.CreateInstance(form,true)) {
            var handle=f.Handle;
            Assert(f.Bounds==SystemInformation.VirtualScreen && f.ClientSize==f.Bounds.Size,"covers entire virtual desktop "+f.Bounds);
            Assert(!f.Visible && f.TopMost && f.FormBorderStyle==FormBorderStyle.None,"hidden test, topmost borderless form");
            using(var bmp=new Bitmap(f.Width,f.Height,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(bmp)) g.Clear(Color.Magenta);
                f.DrawToBitmap(bmp,f.ClientRectangle);
                var data=bmp.LockBits(f.ClientRectangle,ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                int[] pixels=new int[bmp.Width*bmp.Height];
                Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
                bmp.UnlockBits(data);
                Assert(Array.TrueForAll(pixels,p=>(p&0xffffff)==0),"all "+pixels.Length+" pixels RGB 0,0,0");
            }
            var key=form.GetMethod("ProcessCmdKey",flags);
            Assert(!(bool)key.Invoke(f,new object[]{new Message(),Keys.Space}) && !f.IsDisposed,"space does not dismiss");
            Assert((bool)key.Invoke(f,new object[]{new Message(),Keys.Escape}) && f.IsDisposed,"Esc closes window");
        }
        using(var f=(Form)Activator.CreateInstance(form,true)){
            var handle=f.Handle;
            form.GetMethod("OnMouseClick",flags).Invoke(f,new object[]{new MouseEventArgs(MouseButtons.Left,1,10,10,0)});
            Assert(!f.IsDisposed,"single click leaves window open");
            form.GetMethod("OnMouseDoubleClick",flags).Invoke(f,new object[]{new MouseEventArgs(MouseButtons.Left,2,10,10,0)});
            Assert(f.IsDisposed,"left double-click closes window");
        }
    }
}
