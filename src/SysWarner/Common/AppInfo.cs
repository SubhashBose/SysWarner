namespace SysWarner;

internal static class AppInfo
{
    public const string Name = "SysWarner";
    public const string ServiceName = "SysWarner";
    public const string ServiceDisplayName = "SysWarner Sensor Service";
    public const string ServiceDescription =
        "Reads CPU, GPU, memory and drive temperatures for the SysWarner tray app. Remove it from the SysWarner tray menu.";
    public const string PipeName = "SysWarner.Sensors.v1";
    public const string RunValueName = "SysWarner";
    public const string ServiceArg = "--service";
    public const string ElevatedArg = "--elevated";

    /// <summary>x.y.z (x.y from the project file, z from the release workflow).</summary>
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public static string ExePath =>
        Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine the executable path.");

    public static string ExeDir => Path.GetDirectoryName(ExePath)!;

    /// <summary>
    /// One tray app per session and program folder. Per folder, so a copy elsewhere (with its own
    /// settings) can't block this one from starting.
    /// </summary>
    public static string TrayMutexName
    {
        get
        {
            var hash = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(ExeDir).TrimEnd('\\').ToUpperInvariant()));
            return @"Local\SysWarner.Tray." + Convert.ToHexString(hash, 0, 8);
        }
    }

    public static bool SamePath(string? a, string? b)
    {
        if (a is null || b is null)
            return false;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Extracts the executable from a command line such as <c>"C:\x y\SysWarner.exe" --service</c>.</summary>
    public static string? ExeFromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return null;

        string s = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (s.StartsWith('"'))
        {
            int end = s.IndexOf('"', 1);
            return end > 1 ? s[1..end] : null;
        }

        int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe >= 0 ? s[..(exe + 4)] : s;
    }
}

internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Cancelled = 2;
}
