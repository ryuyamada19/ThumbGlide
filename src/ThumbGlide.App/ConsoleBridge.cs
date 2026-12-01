using ThumbGlide.App.Interop;

namespace ThumbGlide.App;

/// <summary>
/// Gives the WinExe diagnostic modes a console: the parent terminal when there
/// is one, otherwise a newly allocated window.
/// </summary>
internal static class ConsoleBridge
{
    public static void Attach()
    {
        if (NativeMethods.GetConsoleWindow() != IntPtr.Zero)
        {
            return;
        }

        if (!NativeMethods.AttachConsole(NativeMethods.AttachParentProcess))
        {
            NativeMethods.AllocConsole();
        }

        Rebind();
    }

    private static void Rebind()
    {
        try
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        }
        catch (IOException)
        {
        }

        try
        {
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
        }
        catch (IOException)
        {
        }
    }
}
