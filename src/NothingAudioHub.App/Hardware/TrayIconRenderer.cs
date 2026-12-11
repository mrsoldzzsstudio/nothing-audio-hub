using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Renders a crisp minimalist Nothing OS dot-matrix battery indicator icon for the Windows system tray.
/// Displays 5 dot-matrix level bars + Nothing Red active/low-battery pulse dot.
/// </summary>
public static class TrayIconRenderer
{
    public static Icon CreateDotMatrixBatteryIcon(int? batteryPercent, bool isConnected, bool isDarkTaskbar = true)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Minimalist matte dark capsule tile
        Color bg = Color.FromArgb(245, 11, 11, 13);
        Color border = isConnected ? Color.FromArgb(255, 58, 58, 66) : Color.FromArgb(255, 38, 38, 44);
        Color dotLit = Color.FromArgb(255, 242, 242, 242);
        Color dotDim = Color.FromArgb(90, 142, 142, 152);
        Color nothingRed = Color.FromArgb(255, 215, 25, 33);

        using (var bgBrush = new SolidBrush(bg))
        using (var borderPen = new Pen(border, 1.5f))
        using (var path = CreateRoundedRect(new RectangleF(1.5f, 1.5f, size - 3f, size - 3f), 7f))
        {
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);
        }

        // Top-right Nothing Red live indicator dot (or low-battery warning)
        bool lowBattery = batteryPercent.HasValue && batteryPercent.Value <= 20;
        Color statusColor = (isConnected || lowBattery) ? nothingRed : Color.FromArgb(140, 142, 142, 152);
        using (var statusBrush = new SolidBrush(statusColor))
        {
            g.FillEllipse(statusBrush, size - 9.5f, 5.0f, 4.2f, 4.2f);
        }

        // 5-column dot-matrix battery level grid (bottom half)
        int pct = batteryPercent ?? 0;
        int litCols = batteryPercent.HasValue
            ? Math.Clamp((int)Math.Ceiling(pct / 20.0), 1, 5)
            : 0;

        float startX = 6.0f;
        float gapX = 4.4f;
        float dotDiameter = 2.8f;

        using var litBrush = new SolidBrush(lowBattery ? nothingRed : dotLit);
        using var dimBrush = new SolidBrush(dotDim);

        for (int col = 0; col < 5; col++)
        {
            bool colLit = col < litCols;
            Brush brush = colLit ? litBrush : dimBrush;
            float x = startX + col * gapX;

            // 3 vertical dots per column forming a tactile dot-matrix meter
            for (int row = 0; row < 3; row++)
            {
                float y = 13.5f + row * 4.4f;
                g.FillEllipse(brush, x, y, dotDiameter, dotDiameter);
            }
        }

        // Top-left 2 tiny structural dots (Nothing industrial signature)
        g.FillEllipse(dimBrush, 6.0f, 5.8f, 2.4f, 2.4f);
        g.FillEllipse(dimBrush, 10.4f, 5.8f, 2.4f, 2.4f);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
