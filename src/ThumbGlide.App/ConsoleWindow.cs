using ThumbGlide.App.Interop;

namespace ThumbGlide.App;

internal static class ConsoleWindow
{
    /// <summary>
    /// The tray app is a console-subsystem executable so diagnostics can be
    /// piped. When Windows created a console solely for this process (Explorer,
    /// Run key), detach it. A console shared with a terminal is left alone so
    /// the user's window is never yanked away.
    /// </summary>
    public static void DetachIfPrivate()
    {
        var window = NativeMethods.GetConsoleWindow();
        if (window == IntPtr.Zero)
        {
            return;
        }

        var processes = new uint[2];
        var count = NativeMethods.GetConsoleProcessList(processes, (uint)processes.Length);
        if (count <= 1)
        {
            NativeMethods.FreeConsole();
        }
    }
}
