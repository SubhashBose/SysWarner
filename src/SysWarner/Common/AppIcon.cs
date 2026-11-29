namespace SysWarner;

/// <summary>The program icon (SysWarner.ico, embedded in the exe), for windows that show one.</summary>
internal static class AppIcon
{
    private static Icon? _icon;

    /// <summary>All sizes of the icon; Windows picks the right one for the DPI. Shared, don't dispose.</summary>
    public static Icon? Value => _icon ??= Load();

    private static Icon? Load()
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("SysWarner.ico");
        return stream is null ? null : new Icon(stream);
    }
}
