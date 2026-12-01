using System.Diagnostics;
using System.Runtime.InteropServices;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Reads what classic Win32 windows report about scrolling. Deliberately
/// conservative: a window only counts as vertical-only when it exposes a real
/// vertical scroll range and no horizontal one, so browsers and other
/// custom-drawn surfaces stay unknown rather than being re-mapped by mistake.
/// </summary>
/// <remarks>
/// Everything here is reachable from the hook thread (a handful of cheap
/// user32 calls), and it only runs for horizontal wheel events, which are rare.
/// Chromium-based windows report nothing through <c>GetScrollInfo</c>; they are
/// handled by <see cref="ScrollAbilitySampler"/> instead.
/// </remarks>
internal static class ScrollRangeProbe
{
    private const int SbHorizontal = 0;
    private const int SbVertical = 1;
    private const uint SifRange = 0x1;
    private const uint SifPage = 0x2;
    private const int MaxAncestors = 16;
    private const int MaxProcessNameEntries = 128;

    private static readonly object ProcessNameGate = new();
    private static readonly Dictionary<uint, string?> ProcessNames = new();

    public static HorizontalVerdict Probe(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return HorizontalVerdict.Unknown;
        }

        if (HasScrollableRange(window, SbHorizontal))
        {
            return HorizontalVerdict.Horizontal;
        }

        if (HasScrollableRange(window, SbVertical))
        {
            return HorizontalVerdict.Vertical;
        }

        return HorizontalVerdict.Unknown;
    }

    /// <summary>
    /// Whether the window is positively known to scroll vertically only. Kept
    /// for the smoke tests and for callers that only need the fold decision.
    /// </summary>
    public static bool ShouldFallbackToVertical(IntPtr window) =>
        Probe(window) == HorizontalVerdict.Vertical;

    /// <summary>
    /// The control that owns input in the foreground window. <c>GetFocus</c>
    /// only works for the calling thread, so this uses the foreground thread's
    /// GUI state instead.
    /// </summary>
    public static IntPtr ForegroundFocusWindow()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var thread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        if (thread == 0)
        {
            return foreground;
        }

        var info = new NativeMethods.GuiThreadInfo
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.GuiThreadInfo>(),
        };

        if (!NativeMethods.GetGUIThreadInfo(thread, ref info))
        {
            return foreground;
        }

        return info.Focus != IntPtr.Zero ? info.Focus : foreground;
    }

    /// <summary>
    /// Chromium/Electron windows expose their scroll state through UI
    /// Automation instead of Win32 scroll ranges. The class name is the cheap
    /// way to recognise them without touching accessibility.
    /// </summary>
    public static bool IsChromium(IntPtr window)
    {
        var className = ClassName(window);
        return className is not null &&
            className.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal);
    }

    public static string? ClassName(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return null;
        }

        var buffer = new char[256];
        var length = NativeMethods.GetClassName(window, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : null;
    }

    /// <summary>
    /// Window caption, or null when it cannot be read. Uses
    /// <c>SendMessageTimeout</c> rather than <c>GetWindowText</c>: a hung page
    /// must not stall the probe, and the sampler calls this once a second.
    /// </summary>
    public static string? Title(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return null;
        }

        var buffer = new char[512];
        var answered = NativeMethods.SendMessageTimeout(
            window,
            NativeMethods.WmGetText,
            (IntPtr)buffer.Length,
            buffer,
            NativeMethods.SmtoBlock | NativeMethods.SmtoAbortIfHung,
            50,
            out var result);
        if (answered == IntPtr.Zero)
        {
            return null;
        }

        var length = (int)result;
        return length > 0 && length <= buffer.Length
            ? new string(buffer, 0, length)
            : null;
    }

    /// <summary>
    /// Process name of a window, without the <c>.exe</c> suffix. Cached per
    /// process id because the hook only asks when <c>hscroll_apps</c> is used.
    /// </summary>
    public static string? ProcessName(IntPtr window)
    {
        if (window == IntPtr.Zero ||
            NativeMethods.GetWindowThreadProcessId(window, out var processId) == 0 ||
            processId == 0)
        {
            return null;
        }

        lock (ProcessNameGate)
        {
            if (ProcessNames.TryGetValue(processId, out var cached))
            {
                return cached;
            }
        }

        string? name = null;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            name = process.ProcessName;
        }
        catch (ArgumentException)
        {
            // The process exited between the window query and this lookup.
        }
        catch (InvalidOperationException)
        {
        }

        lock (ProcessNameGate)
        {
            if (ProcessNames.Count >= MaxProcessNameEntries)
            {
                ProcessNames.Clear();
            }

            ProcessNames[processId] = name;
        }

        return name;
    }

    private static bool HasScrollableRange(IntPtr window, int bar)
    {
        var current = window;
        for (var depth = 0; depth < MaxAncestors && current != IntPtr.Zero; ++depth)
        {
            if (HasRange(current, bar))
            {
                return true;
            }

            current = NativeMethods.GetParent(current);
        }

        return false;
    }

    private static bool HasRange(IntPtr window, int bar)
    {
        var info = new NativeMethods.ScrollInfo
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.ScrollInfo>(),
            Mask = SifRange | SifPage,
        };

        if (!NativeMethods.GetScrollInfo(window, bar, ref info))
        {
            return false;
        }

        // Edit controls report a bogus range for an axis they cannot scroll
        // (max=100, page=0). A real scrollbar always has a non-zero page.
        if (info.Page == 0)
        {
            return false;
        }

        // nMax - nMin + 1 is the total number of scroll units; the page is how
        // many of them fit at once. Equal means there is nothing to scroll.
        var total = (long)info.Max - info.Min + 1;
        return info.Max > info.Min && total > info.Page;
    }
}
