using SysWarner.Service;
using SysWarner.Tray;

namespace SysWarner.Setup;

/// <summary>Admin-only tasks. Run in a short-lived process started through UAC (or in-process if already elevated).</summary>
internal static class ElevatedActions
{
    public const string InstallService = "install-service";
    public const string StartService = "start-service";
    public const string UninstallService = "uninstall-service";
    public const string AutostartAllOn = "autostart-all-on";
    public const string AutostartAllOff = "autostart-all-off";
    public const string RemoveMachineParts = "remove-machine";
    public const string SensorReport = "sensor-report";
    public const string SaveSettings = "save-settings"; // argument: temp JSON file written by the tray app
    public const string InstallPawnIo = "install-pawnio";
    public const string UninstallPawnIo = "uninstall-pawnio";
    public const string WithPawnIo = "with-pawnio"; // argument for RemoveMachineParts

    public static int Run(string action, string? argument = null)
    {
        if (!Elevation.IsElevated)
        {
            MessageBox.Show("Administrator rights are required for this action.", AppInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return ExitCodes.Failed;
        }

        try
        {
            switch (action)
            {
                case InstallService:
                    if (!ConfirmFolderIsSafe())
                        return ExitCodes.Cancelled;
                    ServiceInstaller.Install(AppInfo.ExePath);
                    return ExitCodes.Ok;

                case StartService:
                    ServiceInstaller.Start();
                    return ExitCodes.Ok;

                case UninstallService:
                    ServiceInstaller.Uninstall();
                    return ExitCodes.Ok;

                case AutostartAllOn:
                    Autostart.Enable(AutostartScope.AllUsers, AppInfo.ExePath);
                    return ExitCodes.Ok;

                case AutostartAllOff:
                    Autostart.Disable(AutostartScope.AllUsers);
                    return ExitCodes.Ok;

                case RemoveMachineParts:
                    ServiceInstaller.Uninstall(); // first: it holds the driver open
                    Autostart.Disable(AutostartScope.AllUsers);
                    if (argument == WithPawnIo && PawnIoInfo.GetInstalledVersion() is not null)
                        TellIfRebootNeeded(PawnIoInstaller.Uninstall());
                    return ExitCodes.Ok;

                case InstallPawnIo:
                    TellIfRebootNeeded(PawnIoInstaller.InstallOrUpdate());
                    return ExitCodes.Ok;

                case UninstallPawnIo:
                    TellIfRebootNeeded(PawnIoInstaller.Uninstall());
                    return ExitCodes.Ok;

                case SensorReport:
                    ShowSensorReport();
                    return ExitCodes.Ok;

                case SaveSettings:
                    // Re-serialize rather than copy, so only valid settings ever land in the program folder.
                    var settings = AppSettings.FromJson(File.ReadAllText(argument ?? throw new ArgumentException("No settings file given.")))
                                   ?? throw new InvalidDataException("The settings file is empty.");
                    settings.Save();
                    return ExitCodes.Ok;

                default:
                    MessageBox.Show($"Unknown action: {action}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return ExitCodes.Failed;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, $"{AppInfo.Name}: {action} failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return ExitCodes.Failed;
        }
    }

    private static void TellIfRebootNeeded(bool rebootRequired)
    {
        if (rebootRequired)
            MessageBox.Show("The PawnIO driver change finishes after you restart Windows.", AppInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static bool ConfirmFolderIsSafe()
    {
        var issues = FolderSecurity.FindNonAdminWriteAccess(AppInfo.ExePath);
        if (issues.Count == 0)
            return true;

        var shown = issues.Take(6).Select(i => "• " + i).ToList();
        if (issues.Count > shown.Count)
            shown.Add("• …");

        string text =
            "The SysWarner service runs with full system rights (LocalSystem), but this location can be " +
            "changed by accounts that are not administrators:\n\n" +
            string.Join("\n", shown) +
            "\n\nAnyone who can write there could replace SysWarner.exe and take full control of this PC.\n" +
            "Recommended: move the SysWarner folder somewhere protected, such as C:\\Program Files\\SysWarner, " +
            "and install the service from there.\n\nInstall from this folder anyway?";

        return MessageBox.Show(text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private static void ShowSensorReport()
    {
        string report;
        try
        {
            using var reader = new SensorReader(SensorOptions.All);
            report = reader.BuildReport();
        }
        catch (Exception ex)
        {
            report = "Failed to read sensors:\r\n" + ex;
        }

        using var form = new Form
        {
            Text = "SysWarner sensor report",
            Icon = AppIcon.Value,
            StartPosition = FormStartPosition.CenterScreen,
            AutoScaleMode = AutoScaleMode.Dpi,
        };
        form.Size = new Size(form.LogicalToDeviceUnits(860), form.LogicalToDeviceUnits(620)); // 860×620 at 100 %
        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9.5f),
            Text = report,
        };
        var copy = new Button { Text = "Copy to clipboard", AutoSize = true };
        copy.Click += (_, _) => Clipboard.SetText(report);
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(6),
        };
        bar.Controls.Add(copy);
        form.Controls.Add(box);
        form.Controls.Add(bar);
        form.ShowDialog();
    }
}
