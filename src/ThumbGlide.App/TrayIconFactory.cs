using System.Drawing;
using System.Drawing.Drawing2D;
using ThumbGlide.App.Interop;

namespace ThumbGlide.App;

/// <summary>Draws the tray glyph at runtime so the build carries no binary assets.</summary>
internal static class TrayIconFactory
{
    public static Icon Create(bool enabled)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        var accent = enabled
            ? Color.FromArgb(255, 255, 145, 77)
            : Color.FromArgb(255, 138, 146, 158);

        using var body = new SolidBrush(Color.FromArgb(255, 24, 28, 34));
        using var outline = new Pen(accent, 2.4f);
        using var wheel = new SolidBrush(accent);

        graphics.FillEllipse(body, 6.5f, 1.5f, 19f, 29f);
        graphics.DrawEllipse(outline, 6.5f, 1.5f, 19f, 29f);
        graphics.FillRectangle(wheel, 14.4f, 5.5f, 3.2f, 8f);

        if (!enabled)
        {
            // The color already changes, but a slash keeps the state legible
            // for color-blind users and in high-contrast themes.
            using var slash = new Pen(Color.FromArgb(255, 236, 240, 246), 3.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            graphics.DrawLine(slash, 8.5f, 25.5f, 23.5f, 6.5f);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }
}
