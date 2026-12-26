using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace AirPodsTray;

public static class TrayIconRenderer
{
    /// <summary>畫出電量數字；沒有資料時畫一條橫線。</summary>
    public static Bitmap Draw(int? battery, bool lightTaskbar, int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        var normal = lightTaskbar ? Color.Black : Color.White;
        if (battery is not { } value)
        {
            using var pen = new Pen(Color.FromArgb(150, normal), Math.Max(2f, size / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, size * 0.25f, size / 2f, size * 0.75f, size / 2f);
            return bitmap;
        }

        var text = value.ToString();
        using var path = new GraphicsPath();
        using var family = new FontFamily("Segoe UI");
        path.AddString(text, family, (int)FontStyle.Bold, size, PointF.Empty, StringFormat.GenericTypographic);

        // 依實際字形縮放到填滿圖示，三位數也看得清楚。
        var bounds = path.GetBounds();
        var scale = Math.Min((size - 1) / bounds.Width, size * 0.8f / bounds.Height);
        using var matrix = new Matrix();
        matrix.Translate(size / 2f, size / 2f);
        matrix.Scale(scale, scale);
        matrix.Translate(-(bounds.X + bounds.Width / 2), -(bounds.Y + bounds.Height / 2));
        path.Transform(matrix);
        using var brush = new SolidBrush(value <= TrayApp.LowBattery ? Theme.Low : normal);
        g.FillPath(brush, path);
        return bitmap;
    }

    public static void Apply(NotifyIcon target, Bitmap bitmap)
    {
        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            var previous = target.Icon;
            target.Icon = (Icon)borrowed.Clone();
            previous?.Dispose();
        }
        finally { DestroyIcon(handle); }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint handle);
}
