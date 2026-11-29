namespace SysWarner.Tray;

/// <summary>
/// Heading row for the top of the tray menu: icon + bold italic text, drawn from the left edge over the
/// menu's grey image column. Disabled, so it can't be clicked or highlighted, but painted in normal colors.
/// </summary>
internal sealed class MenuHeaderItem : ToolStripMenuItem
{
    private readonly Bitmap? _image;

    public MenuHeaderItem(string text, Icon? icon) : base(text)
    {
        Enabled = false;
        Font = new Font(Font.FontFamily, Font.SizeInPoints + 1f, FontStyle.Bold | FontStyle.Italic);
        _image = icon is null ? null : new Icon(icon, SystemInformation.SmallIconSize).ToBitmap();
    }

    private int Scale(int value) => value * (Owner?.DeviceDpi ?? 96) / 96;

    public override Size GetPreferredSize(Size constrainingSize)
    {
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix);
        int imageWidth = _image is null ? 0 : _image.Width + Scale(6);
        int height = Math.Max(text.Height, _image?.Height ?? 0) + Scale(8);
        return new Size(Scale(6) + imageWidth + text.Width + Scale(6), height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // Not calling base: that would draw the image column and grey (disabled) text.
        var bounds = new Rectangle(Point.Empty, Size);
        var background = (Owner?.Renderer as ToolStripProfessionalRenderer)?.ColorTable.ToolStripDropDownBackground
                         ?? SystemColors.Menu;
        using (var brush = new SolidBrush(background))
            e.Graphics.FillRectangle(brush, bounds);

        int x = Scale(6);
        if (_image is not null)
        {
            e.Graphics.DrawImage(_image, x, (bounds.Height - _image.Height) / 2, _image.Width, _image.Height);
            x += _image.Width + Scale(6);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(x, 0, bounds.Width - x, bounds.Height),
            SystemColors.MenuText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _image?.Dispose();
        base.Dispose(disposing);
    }
}
