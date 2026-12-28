using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

// The UU host service also runs when no one is connected. Only an active
// privacy window owned by its server in this desktop counts as a signal.
internal static class UuPrivacy
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string title);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    internal static bool Visible()
    {
        IntPtr window = IntPtr.Zero;
        for (int i=0; i<32; ++i)
        {
            window = FindWindowExW(IntPtr.Zero, window, null, "GameViewerPrivacyMonitorWindowName");
            if (window == IntPtr.Zero) break;
            uint pid;
            if (!IsWindowVisible(window) || GetWindowThreadProcessId(window, out pid)==0) continue;
            try
            {
                using (var owner = Process.GetProcessById((int)pid))
                    if (String.Equals(owner.ProcessName,"GameViewerServer",StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        return false;
    }
}

internal sealed class RemoteGuard
{
    internal bool Active { get; private set; }
    int missing;

    // Ignore brief gaps when UU changes resolutions or recreates its window.
    internal bool Update(bool visible)
    {
        bool previous = Active;
        if (visible) { Active = true; missing = 0; }
        else if (Active && ++missing >= 3) { Active = false; missing = 0; }
        return Active != previous;
    }
}
