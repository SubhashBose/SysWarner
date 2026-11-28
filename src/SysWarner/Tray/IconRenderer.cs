using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace SysWarner.Tray;

/// <summary>Draws the tray icon at runtime (a coloured badge with a number), so no .ico file is needed.</summary>
internal static class IconRenderer
{
    public static readonly Color Normal = Color.FromArgb(34, 139, 74);
    public static readonly Color Alarm = Color.FromArgb(200, 36, 36);
    public static readonly Color NoData = Color.FromArgb(110, 110, 110);

    public static Icon Render(string text, Color background)
    {
        var size = SystemInformation.SmallIconSize;
        using var bitmap = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            float radius = size.Width / 4f;
            using (var path = RoundedRect(new RectangleF(0, 0, size.Width - 1, size.Height - 1), radius))
            using (var brush = new SolidBrush(background))
                g.FillPath(brush, path);

            float fontPx = size.Height * (text.Length >= 3 ? 0.46f : 0.62f);
            using var font = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, size.Width, size.Height), format);
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone(); // owns its own copy, so we can free the GDI handle
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
