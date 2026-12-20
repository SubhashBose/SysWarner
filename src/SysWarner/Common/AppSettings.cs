using System.Security.AccessControl;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SysWarner;

/// <summary>
/// Portable settings, stored next to the exe as SysWarner.settings.json (only written when the user saves).
/// Shared by every user who runs this copy of SysWarner. The service reads it too, but only to decide
/// which sensors to open (<see cref="SensorOptions"/>).
/// </summary>
internal sealed class AppSettings
{
    // Each value has a warning and a critical limit (critical must be higher).
    public bool CpuTempEnabled { get; set; } = true;
    public int CpuTempWarningC { get; set; } = 85;
    public int CpuTempCriticalC { get; set; } = 95;
    public bool GpuTempEnabled { get; set; } = true;
    public int GpuTempWarningC { get; set; } = 85;
    public int GpuTempCriticalC { get; set; } = 95;
    public bool RamUsageEnabled { get; set; } = true;
    public int RamUsageWarningPercent { get; set; } = 90;
    public int RamUsageCriticalPercent { get; set; } = 97;
    public bool RamTempEnabled { get; set; } = true;
    public int RamTempWarningC { get; set; } = 75;
    public int RamTempCriticalC { get; set; } = 85;
    public bool DriveTempEnabled { get; set; } = true; // SSD/NVMe
    public int DriveTempWarningC { get; set; } = 65;
    public int DriveTempCriticalC { get; set; } = 75;
    public bool HddTempEnabled { get; set; } = false; // opt-in: sleeping disks are skipped (see DiskPowerState), but that depends on the disk and driver
    public int HddTempWarningC { get; set; } = 50;
    public int HddTempCriticalC { get; set; } = 55;

    public int SustainSeconds { get; set; } = 10;
    public int RepeatMinutes { get; set; } = 10;
    public AlertAction WarningAction { get; set; } = AlertAction.ShowAlert;
    public AlertAction CriticalAction { get; set; } = AlertAction.NoDismiss;
    public PopupPosition PopupPosition { get; set; } = PopupPosition.BottomRight;
    /// <summary>Windows notification instead of the red popup (actions and popup position then don't apply).</summary>
    public bool NotificationInsteadOfPopup { get; set; } = false;
    public bool ShowServiceHint { get; set; } = true;
    public bool HideExitMenuItem { get; set; } = false;
    /// <summary>The service starts the tray app for every logged-on user and again if it's closed.</summary>
    public bool KeepRunning { get; set; } = false;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }, // "BottomCenter" rather than 1 in the file
    };

    public static string FilePath => Path.Combine(AppInfo.ExeDir, "SysWarner.settings.json");

    /// <summary>Used to notice changes saved by another user's tray app.</summary>
    public static DateTime? LastWriteUtc
    {
        get
        {
            try
            {
                return File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return FromJson(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception)
        {
            // Corrupt, unreadable or mid-write: fall back to defaults.
        }
        return new AppSettings();
    }

    /// <summary>
    /// Throws <see cref="UnauthorizedAccessException"/> if this account can't write the settings file.
    /// Writes a temp file and renames it over the old one, so readers never see a half-written file.
    /// A renamed file keeps the temp file's permissions, so the old file's permissions are copied onto it
    /// first: an admin who made the settings file read-only for users keeps it that way.
    /// </summary>
    public void Save()
    {
        string temp = FilePath + ".tmp";
        try
        {
            File.WriteAllText(temp, ToJson());
            if (File.Exists(FilePath))
            {
                // Passing the object from GetAccessControl straight to SetAccessControl writes nothing: .NET only
                // writes the parts it has marked as changed. Loading the permissions into a new object marks them.
                var old = new FileInfo(FilePath).GetAccessControl(AccessControlSections.Access);
                var copy = new FileSecurity();
                copy.SetSecurityDescriptorBinaryForm(old.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
                copy.SetAccessRuleProtection(old.AreAccessRulesProtected, preserveInheritance: true);
                new FileInfo(temp).SetAccessControl(copy);
            }
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception)
            {
                // Not ours to delete, or already gone.
            }
            throw;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static AppSettings? FromJson(string json) => JsonSerializer.Deserialize<AppSettings>(json, Json);

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

internal enum PopupPosition
{
    BottomRight,
    BottomCenter,
    ScreenCenter,
}

/// <summary>How the popup behaves for a level. Ordered from least to most insistent.</summary>
internal enum AlertAction
{
    ShowAlert,      // Dismiss button available at once
    DelayedDismiss, // Dismiss button enabled after 10 seconds
    NoDismiss,      // no Dismiss button: closes only when the values are back to normal
}
