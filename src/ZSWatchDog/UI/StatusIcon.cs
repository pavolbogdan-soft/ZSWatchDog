using System.Drawing.Drawing2D;
using ZSWatchDog.Models;

namespace ZSWatchDog.UI;

/// <summary>
/// A dynamically drawn 16x16 traffic-light icon. Owns the native HICON and destroys it on dispose,
/// because <see cref="Icon.FromHandle"/> does not take ownership of the handle.
/// </summary>
internal sealed class StatusIcon : IDisposable
{
    private const int Size = 16;
    private IntPtr _handle;

    private StatusIcon(Icon icon, IntPtr handle)
    {
        Icon = icon;
        _handle = handle;
    }

    public Icon Icon { get; }

    public static StatusIcon Create(ZscalerStatus status)
    {
        // The tray sits on the Windows taskbar, not in an app window: keep the same colours in every app theme.
        Color fill = ThemePalette.Dark.StatusColor(status is ZscalerStatus.Red or ZscalerStatus.Yellow ? status : ZscalerStatus.Green);

        using var bitmap = new Bitmap(Size, Size);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var circle = new RectangleF(1f, 1f, Size - 2.5f, Size - 2.5f);
            using (var brush = new SolidBrush(fill))
            {
                g.FillEllipse(brush, circle);
            }

            using (var highlight = new SolidBrush(Color.FromArgb(110, Color.White)))
            {
                g.FillEllipse(highlight, 4f, 3f, 5f, 4f);
            }

            using var outline = new Pen(ControlPaint.Dark(fill, 0.2f), 1f);
            g.DrawEllipse(outline, circle);
        }

        IntPtr handle = bitmap.GetHicon();
        return new StatusIcon(Icon.FromHandle(handle), handle);
    }

    public void Dispose()
    {
        Icon.Dispose();
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
