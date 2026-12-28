using System;
using System.Runtime.InteropServices;

// Windows reports only the timestamp of the most recent input in this session.
internal static class Idle
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput input);

    internal static bool TryRead(out uint tick)
    {
        var input = new LastInput { Size = (uint)Marshal.SizeOf(typeof(LastInput)) };
        bool ok = GetLastInputInfo(ref input);
        tick = input.Time;
        return ok;
    }

    internal static uint Now { get { return unchecked((uint)Environment.TickCount); } }

    internal static bool Due(uint now, uint lastInput, uint armedAt, uint delay)
    {
        // Use unsigned subtraction across the 32-bit tick counter rollover.
        uint elapsed = Math.Min(unchecked(now - lastInput), unchecked(now - armedAt));
        return elapsed >= delay && elapsed < 0x80000000u;
    }
}
