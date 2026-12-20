using System.Diagnostics;
using System.ServiceProcess;
using SysWarner.Setup;

namespace SysWarner.Tray;

internal sealed class TrayApp : ApplicationContext
{
    private const double Hysteresis = 3; // °C or %

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly SensorClient _client = new();
    private readonly Metric _cpu = new(), _gpu = new(), _ramUsage = new(), _ramTemp = new(), _drive = new(), _hdd = new();
    private AppSettings _settings = AppSettings.Load();
    private DateTime? _settingsStamp = AppSettings.LastWriteUtc;
    private AlertPopup? _popup;
    private static readonly TimeSpan MinTimeBetweenWarnings = TimeSpan.FromMinutes(1);
    private DateTime? _lastWarningUtc;
    private readonly HashSet<AlertRule> _warned = []; // values included in a warning the user has seen
    private IEnumerable<AlertRule> AllRules =>
        new[] { _cpu, _gpu, _ramUsage, _ramTemp, _drive, _hdd }.SelectMany(m => new[] { m.Warning, m.Critical });

    /// <summary>One monitored value: a rule for its warning limit and one for its critical limit.</summary>
    private sealed class Metric
    {
        public readonly AlertRule Warning = new();
        public readonly AlertRule Critical = new(isCritical: true);
    }
    private SettingsForm? _settingsForm;
    private bool _busy;
    private string _iconKey = "";

    // Status lines (read-only)
    private readonly ToolStripMenuItem _cpuItem = StatusItem(), _ramItem = StatusItem(), _ramTempItem = StatusItem(),
        _gpuItem = StatusItem(), _driveItem = StatusItem(), _hddItem = StatusItem();

    // PawnIO driver submenu
    private readonly ToolStripMenuItem _driverMenu = new("PawnIO driver");
    private readonly ToolStripMenuItem _drvVersionItem = StatusItem();
    private readonly ToolStripMenuItem _drvInstall = new("Install PawnIO driver");
    private readonly ToolStripMenuItem _drvUninstall = new("Uninstall PawnIO driver…");
    private readonly ToolStripMenuItem _drvMissing = new($"{PawnIoInfo.SetupFileName} is not next to SysWarner.exe: open download page…");

    // Service submenu
    private readonly ToolStripMenuItem _serviceMenu = new("SysWarner service");
    private readonly ToolStripMenuItem _svcPathItem = StatusItem();
    private readonly ToolStripMenuItem _svcInstall = new("Install service from this folder");
    private readonly ToolStripMenuItem _svcStart = new("Start service");
    private readonly ToolStripMenuItem _svcUninstall = new("Uninstall service");

    // Autostart submenu
    private readonly ToolStripMenuItem _autostartMenu = new("Start at login");
    private readonly ToolStripMenuItem _autoOff = new("Off");
    private readonly ToolStripMenuItem _autoUser = new("Current user only");
    private readonly ToolStripMenuItem _autoAll = new("All users (needs admin)");

    public TrayApp()
    {
        ProcessProtection.Apply(_settings.KeepRunning);
        BuildMenu();
        _notifyIcon = new NotifyIcon
        {
            Icon = IconRenderer.Render("…", IconRenderer.NoData),
            Text = AppInfo.Name,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => OpenSettings();

        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();

        ShowSetupHint();
    }

    /// <summary>
    /// Startup tip naming what each missing piece adds: the service reads GPU and drive temperatures
    /// by itself; CPU and RAM temperatures additionally need the PawnIO driver.
    /// </summary>
    private void ShowSetupHint()
    {
        if (!_settings.ShowServiceHint)
            return;
        bool noService = ServiceInstaller.GetStatus() is null;
        bool noPawnIo = PawnIoInfo.GetInstalledVersion() is null;

        string? text = (noService, noPawnIo) switch
        {
            (true, true) =>
                "Only RAM usage is monitored right now. Right-click this icon:\n" +
                "• Service → Install: adds GPU and drive temperatures\n" +
                "• PawnIO driver → Install: also adds CPU and RAM temperatures",
            (true, false) =>
                "Only RAM usage is monitored right now. Right-click this icon and choose Service → Install " +
                "to add CPU, GPU, RAM and drive temperatures.",
            (false, true) =>
                "CPU and RAM temperatures need the PawnIO driver. Right-click this icon and choose " +
                "PawnIO driver → Install.",
            _ => null,
        };
        if (text is not null)
            _notifyIcon.ShowBalloonTip(10_000, AppInfo.Name, text, ToolTipIcon.Info);
    }

    // ------------------------------------------------------------------ menu

    private static ToolStripMenuItem StatusItem() => new() { Enabled = false };
    private readonly ToolStripMenuItem _exitItem = new("Exit");

    private void BuildMenu()
    {
        _serviceMenu.DropDownItems.AddRange([_svcPathItem, _svcInstall, _svcStart, _svcUninstall]);
        _svcInstall.Click += (_, _) => RunBusy(() => RunMachineAction(ElevatedActions.InstallService));
        _svcStart.Click += (_, _) => RunBusy(() => RunMachineAction(ElevatedActions.StartService));
        _svcUninstall.Click += (_, _) => RunBusy(() => RunMachineAction(ElevatedActions.UninstallService));

        _autostartMenu.DropDownItems.AddRange([_autoOff, _autoUser, _autoAll]);
        _autoOff.Click += (_, _) => RunBusy(() => SetAutostart(null));
        _autoUser.Click += (_, _) => RunBusy(() => SetAutostart(AutostartScope.CurrentUser));
        _autoAll.Click += (_, _) => RunBusy(() => SetAutostart(AutostartScope.AllUsers));

        _driverMenu.DropDownItems.AddRange([_drvVersionItem, _drvInstall, _drvUninstall, _drvMissing]);
        _drvInstall.Click += (_, _) => RunBusy(() => RunMachineAction(ElevatedActions.InstallPawnIo));
        _drvUninstall.Click += (_, _) => RunBusy(UninstallPawnIoAsync);
        _drvMissing.Click += (_, _) => OpenUrl(PawnIoInfo.DownloadPage);

        var settings = new ToolStripMenuItem("Settings…", null, (_, _) => OpenSettings());
        settings.Font = new Font(settings.Font, FontStyle.Bold);
        var report = new ToolStripMenuItem("Sensor report (needs admin)…", null,
            (_, _) => RunBusy(() => RunMachineAction(ElevatedActions.SensorReport)));
        var remove = new ToolStripMenuItem("Remove SysWarner from this PC…", null, (_, _) => RunBusy(RemoveFromPcAsync));
        _exitItem.Click += (_, _) => ExitApp();

        var header = new MenuHeaderItem($"{AppInfo.Name} v{AppInfo.Version}", AppIcon.Value);

        _menu.Items.AddRange(
        [
            header,
            new ToolStripSeparator(),
            _cpuItem, _gpuItem, _ramItem, _ramTempItem, _driveItem, _hddItem,
            new ToolStripSeparator(),
            settings, _serviceMenu, _driverMenu, _autostartMenu, report,
            new ToolStripSeparator(),
            remove, _exitItem,
        ]);
        _menu.Opening += (_, _) => RefreshMenu();
    }

    private void RefreshMenu()
    {
        // Exit would only be undone by the service while SysWarner is kept running.
        _exitItem.Visible = !_settings.HideExitMenuItem && !_settings.KeepRunning;

        var installed = PawnIoInfo.GetInstalledVersion();
        var bundled = PawnIoInfo.GetBundledVersion();
        _driverMenu.Text = installed is null ? "PawnIO driver: not installed" : "PawnIO driver: installed";
        _drvVersionItem.Visible = installed is not null;
        _drvVersionItem.Text = $"Currently installed: {installed}";
        _drvInstall.Visible = bundled is not null && (installed is null || bundled > installed);
        _drvInstall.Text = installed is null ? $"Install PawnIO driver {bundled}" : $"Update PawnIO driver to {bundled}";
        _drvInstall.Enabled = !_busy;
        _drvUninstall.Visible = installed is not null;
        _drvUninstall.Enabled = !_busy;
        _drvMissing.Visible = installed is null && bundled is null;

        string? svcPath = ServiceInstaller.GetInstalledExePath();
        var status = ServiceInstaller.GetStatus();
        bool svcHere = AppInfo.SamePath(svcPath, AppInfo.ExePath);
        _serviceMenu.Text = status switch
        {
            null => "SysWarner service: not installed",
            _ when !svcHere => "SysWarner service: installed from another folder",
            ServiceControllerStatus.Running => "SysWarner service: running",
            ServiceControllerStatus.Stopped => "SysWarner service: stopped",
            var s => $"SysWarner service: {s}",
        };
        _svcPathItem.Visible = status is not null && !svcHere;
        _svcPathItem.Text = $"Installed from: {svcPath}";
        _svcInstall.Text = status is null ? "Install service from this folder" : "Reinstall service from this folder";
        _svcStart.Enabled = !_busy && status is not null && status != ServiceControllerStatus.Running;
        _svcUninstall.Enabled = !_busy && status is not null;
        _svcInstall.Enabled = !_busy;
        bool keeping = _settings.KeepRunning && svcHere && status == ServiceControllerStatus.Running;
        if (_settings.KeepRunning && !keeping)
            _serviceMenu.Text += " (needed to keep SysWarner running)";

        string? userPath = Autostart.GetExePath(AutostartScope.CurrentUser);
        string? allPath = Autostart.GetExePath(AutostartScope.AllUsers);
        _autoAll.Checked = allPath is not null;
        _autoUser.Checked = allPath is null && userPath is not null;
        _autoOff.Checked = allPath is null && userPath is null;
        _autoAll.Text = "All users (needs admin)" + OtherFolderSuffix(allPath);
        _autoUser.Text = "Current user only" + OtherFolderSuffix(userPath);
        _autostartMenu.Text = "Start at login: " + (allPath is not null ? "all users" : userPath is not null ? "current user" : "off");
        foreach (ToolStripItem item in _autostartMenu.DropDownItems)
            item.Enabled = !_busy;
        // The service starts SysWarner at every logon, so the Run entries add nothing (and stay harmless).
        _autostartMenu.Enabled = !keeping;
        if (keeping)
            _autostartMenu.Text = "Start at login: handled by the SysWarner service";
    }

    private static string OtherFolderSuffix(string? path) =>
        path is not null && !AppInfo.SamePath(path, AppInfo.ExePath) ? "  (points to another folder)" : "";

    // ------------------------------------------------------------------ monitoring

    private void Tick()
    {
        ReloadSettingsIfChanged();

        var now = DateTime.UtcNow;
        var s = _settings;
        var memory = MemoryInfo.Read();
        var snapshot = _client.Latest;
        var sustain = TimeSpan.FromSeconds(s.SustainSeconds);
        var repeat = TimeSpan.FromMinutes(s.RepeatMinutes);

        // One summary line per ongoing problem, with its current value and level. A value that dropped just
        // below a limit stays at that level until it is 3 below, so the popup shows it cooling down.
        var lines = new List<string>();
        var active = new HashSet<AlertRule>();
        bool anyCritical = false;
        void Check(Metric m, bool enabled, double? value, int warning, int critical, string unit, Func<double, string> describe)
        {
            m.Warning.Update(enabled, value, warning, Hysteresis, sustain, now);
            m.Critical.Update(enabled, value, critical, Hysteresis, sustain, now);
            bool isCritical = m.Critical.IsSustained;
            if (!isCritical && !m.Warning.IsSustained)
                return;
            active.Add(m.Warning); // a critical value is above the warning limit too
            if (isCritical)
            {
                active.Add(m.Critical);
                anyCritical = true;
            }
            if (value is { } v)
                lines.Add(isCritical
                    ? $"CRITICAL: {describe(v)} (critical limit {critical}{unit})"
                    : $"{describe(v)} (warning limit {warning}{unit})");
        }
        Check(_cpu, s.CpuTempEnabled, snapshot?.CpuTempC, s.CpuTempWarningC, s.CpuTempCriticalC, " °C",
            v => $"CPU temperature is {v:0} °C");
        Check(_gpu, s.GpuTempEnabled, snapshot?.GpuTempC, s.GpuTempWarningC, s.GpuTempCriticalC, " °C",
            v => $"GPU temperature is {v:0} °C");
        Check(_ramUsage, s.RamUsageEnabled, memory?.UsedPercent, s.RamUsageWarningPercent, s.RamUsageCriticalPercent, "%",
            v => $"RAM usage is {v:0}%");
        Check(_ramTemp, s.RamTempEnabled, snapshot?.RamTempC, s.RamTempWarningC, s.RamTempCriticalC, " °C",
            v => $"RAM temperature is {v:0} °C");
        Check(_drive, s.DriveTempEnabled, snapshot?.DriveTempC, s.DriveTempWarningC, s.DriveTempCriticalC, " °C",
            v => $"SSD {snapshot?.DriveName} is {v:0} °C");
        // Sleeping hard disks aren't read (that would wake them). A stopped disk is cooling down, so it counts
        // as within limits (0 °C) rather than as missing data, which would keep an HDD warning open.
        Check(_hdd, s.HddTempEnabled, snapshot?.HddAsleep == true ? 0 : snapshot?.HddTempC, s.HddTempWarningC, s.HddTempCriticalC, " °C",
            v => $"Hard disk {snapshot?.HddName} is {v:0} °C");

        _popup?.Configure(s.PopupPosition);
        UpdateWarning(lines, active, anyCritical, now, repeat);

        // Close the popup once every value is 3 °C / 3 % below its warning limit,
        // or when Settings switched to notifications.
        if (_popup is { IsDisposed: false, Visible: true } && (!AllRules.Any(r => r.IsHigh) || s.NotificationInsteadOfPopup))
            _popup.Hide();

        UpdateStatus(snapshot, memory);
    }

    private void UpdateStatus(SensorSnapshot? snapshot, MemoryInfo? memory)
    {
        float? cpu = snapshot?.CpuTempC;
        string cpuReason = snapshot is null ? _client.Status : snapshot.Note ?? "no sensor";
        _cpuItem.Text = cpu is { } c ? $"CPU: {c:0} °C  ({snapshot!.CpuSensor})" : $"CPU temperature: n/a ({cpuReason})";
        _ramItem.Text = memory is { } m ? $"RAM: {m.UsedPercent:0}% used  ({m.UsedGb:0.0} of {m.TotalGb:0.0} GB)" : "RAM: n/a";
        _ramTempItem.Text = snapshot?.RamTempC is { } r ? $"RAM temperature: {r:0} °C" : "RAM temperature: n/a";
        _gpuItem.Text = !_settings.GpuTempEnabled ? "GPU temperature: off"
            : snapshot?.GpuTempC is { } g ? $"GPU: {g:0} °C  ({snapshot.GpuName})" : "GPU temperature: n/a";
        _driveItem.Text = !_settings.DriveTempEnabled ? "SSD/NVMe temperature: off"
            : snapshot?.DriveTempC is { } d ? $"Hottest SSD/NVMe: {d:0} °C  ({snapshot.DriveName})" : "SSD/NVMe temperature: n/a";
        _hddItem.Text = !_settings.HddTempEnabled ? "Hard disk (HDD) temperature: off"
            : snapshot?.HddTempC is { } h ? $"Hottest hard disk: {h:0} °C  ({snapshot.HddName})"
            : snapshot?.HddAsleep == true ? "Hard disks: asleep (not read, so they stay asleep)"
            : "Hard disk (HDD) temperature: n/a";

        bool alarm = AllRules.Any(r => r.IsHigh);
        string badge = cpu is { } t ? Math.Round(t).ToString("0") : memory is { } mm ? Math.Round(mm.UsedPercent).ToString("0") : "?";
        var color = alarm ? IconRenderer.Alarm : cpu is null ? IconRenderer.NoData : IconRenderer.Normal;
        string key = badge + color.ToArgb();
        if (key != _iconKey)
        {
            _iconKey = key;
            var old = _notifyIcon.Icon;
            _notifyIcon.Icon = IconRenderer.Render(badge, color);
            old?.Dispose();
        }

        // Tooltips are limited to 63 characters: add parts in order of importance while they fit.
        var parts = new List<string> { $"CPU {(cpu is { } ct ? $"{ct:0}°C" : "n/a")}" };
        if (snapshot?.GpuTempC is { } gt)
            parts.Add($"GPU {gt:0}°C");
        parts.Add($"RAM {(memory is { } rm ? $"{rm.UsedPercent:0}%" : "n/a")}");
        if (snapshot?.DriveTempC is { } dt)
            parts.Add($"SSD {dt:0}°C");
        if (snapshot?.HddTempC is { } ht)
            parts.Add($"HDD {ht:0}°C");
        if (snapshot?.RamTempC is { } rt)
            parts.Add($"RAM {rt:0}°C");
        string tip = AppInfo.Name + "\n" + parts[0];
        foreach (var part in parts.Skip(1))
            if (tip.Length + 3 + part.Length <= 63)
                tip += " · " + part;
        _notifyIcon.Text = tip;
    }

    /// <summary>
    /// One warning for everything that is high, instead of one per value:
    /// <list type="bullet">
    /// <item>A warning (sound + popup, or a Windows notification) appears when something first goes high,
    /// then once per repeat interval while anything is still high, listing every high value.</item>
    /// <item>In between, an open popup is updated silently, e.g. when RAM also goes high a few
    /// seconds after the CPU did, or as the values change.</item>
    /// <item>A value that goes high while no popup shows it (dismissed) gets a new warning straight
    /// away, but never sooner than a minute after the previous one.</item>
    /// <item>A value reaching its critical limit always warns at once, even right after a dismissed warning.</item>
    /// <item>The popup's behaviour is the most insistent action that applies: the warning action, plus the
    /// critical action while anything is critical.</item>
    /// </list>
    /// </summary>
    private void UpdateWarning(List<string> lines, HashSet<AlertRule> active, bool anyCritical, DateTime now, TimeSpan repeat)
    {
        _warned.RemoveWhere(r => !r.IsHigh); // problem over: may warn about it again later
        if (!AllRules.Any(r => r.IsHigh))
            _lastWarningUtc = null; // everything is back to normal: the next problem warns at once

        if (lines.Count == 0)
            return;

        var action = anyCritical
            ? (AlertAction)Math.Max((int)_settings.WarningAction, (int)_settings.CriticalAction)
            : _settings.WarningAction;
        string message = string.Join(Environment.NewLine, lines);
        bool popupShowing = _popup is { IsDisposed: false, Visible: true };
        bool newCritical = active.Any(r => r.IsCritical && !_warned.Contains(r));
        bool somethingNew = active.Any(r => !_warned.Contains(r));
        var sinceLast = now - _lastWarningUtc;

        // A sound only while something is actually over its limit, not while values sit in the 3-unit margin.
        bool due = active.Any(r => r.IsOverLimit)
                   && (_lastWarningUtc is null
                       || newCritical
                       || (repeat > TimeSpan.Zero && sinceLast >= repeat)
                       || (somethingNew && !popupShowing && sinceLast >= MinTimeBetweenWarnings));
        // An alert that can't be dismissed must be on screen (e.g. after the actions were changed in Settings).
        due |= action == AlertAction.NoDismiss && !popupShowing && !_settings.NotificationInsteadOfPopup;

        if (due)
        {
            RaiseAlert(message, action, anyCritical);
            _lastWarningUtc = now;
            _warned.UnionWith(active);
        }
        else if (popupShowing)
        {
            _popup!.UpdateMessage(message, action, anyCritical); // silent: no sound, no new notification
            _warned.UnionWith(active);
        }
    }

    private void RaiseAlert(string message, AlertAction action, bool critical)
    {
        if (_settings.NotificationInsteadOfPopup)
        {
            // Windows limits the text to 255 characters.
            const int MaxText = 255;
            if (message.Length > MaxText)
                message = message[..(MaxText - 1)] + "…";
            _notifyIcon.ShowBalloonTip(10_000, critical ? "SysWarner CRITICAL" : "SysWarner warning", message,
                critical ? ToolTipIcon.Error : ToolTipIcon.Warning);
            return;
        }
        if (_popup is null || _popup.IsDisposed)
        {
            _popup = new AlertPopup();
            _popup.Configure(_settings.PopupPosition);
        }
        _popup.ShowAlert(message, action, critical);
    }

    // ------------------------------------------------------------------ actions

    private async void RunBusy(Func<Task> action)
    {
        if (_busy)
            return;
        _busy = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Runs an admin action: in-process if already elevated, otherwise via a UAC prompt.</summary>
    private static async Task<bool> RunMachineAction(string action, string? argument = null)
    {
        if (Elevation.IsElevated)
            return ElevatedActions.Run(action, argument) == ExitCodes.Ok;
        return await Elevation.RunElevatedAsync(action, argument) == ExitCodes.Ok;
    }

    /// <param name="scope">null = off.</param>
    private async Task SetAutostart(AutostartScope? scope)
    {
        bool allUsersSet = Autostart.GetExePath(AutostartScope.AllUsers) is not null;
        switch (scope)
        {
            case null:
                Autostart.Disable(AutostartScope.CurrentUser);
                if (allUsersSet)
                    await RunMachineAction(ElevatedActions.AutostartAllOff);
                break;

            case AutostartScope.CurrentUser:
                Autostart.Enable(AutostartScope.CurrentUser, AppInfo.ExePath);
                if (allUsersSet)
                    await RunMachineAction(ElevatedActions.AutostartAllOff);
                break;

            case AutostartScope.AllUsers:
                if (Autostart.IsInsideAUserProfile(AppInfo.ExePath) &&
                    MessageBox.Show(
                        $"SysWarner is inside a user's profile folder:\n{AppInfo.ExeDir}\n\n" +
                        "Other users usually can't open files there, so it won't start for them. " +
                        "Move the SysWarner folder to a shared location (for example C:\\Program Files\\SysWarner) first.\n\n" +
                        "Enable for all users anyway?",
                        AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                    != DialogResult.Yes)
                    return;
                if (await RunMachineAction(ElevatedActions.AutostartAllOn))
                    Autostart.Disable(AutostartScope.CurrentUser); // avoid two entries
                break;
        }
    }

    private const string PawnIoSharedWarning =
        "Other programs (for example FanControl or LibreHardwareMonitor) may also use the PawnIO driver.";

    private async Task UninstallPawnIoAsync()
    {
        if (MessageBox.Show($"Uninstall the PawnIO driver?\n\n{PawnIoSharedWarning}\nSysWarner will show no CPU temperature without it.",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
            != DialogResult.Yes)
            return;
        await RunMachineAction(ElevatedActions.UninstallPawnIo);
    }

    private async Task RemoveFromPcAsync()
    {
        if (MessageBox.Show(
                "This will:\n" +
                "  • stop and remove the SysWarner service\n" +
                "  • remove SysWarner from login startup (current user and all users)\n" +
                "  • optionally uninstall the PawnIO driver (you'll be asked next)\n\n" +
                "The program folder (including SysWarner.settings.json) is not touched; delete it afterwards to finish.\n\nContinue?",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
            != DialogResult.Yes)
            return;

        bool removePawnIo = PawnIoInfo.GetInstalledVersion() is not null &&
            MessageBox.Show($"Also uninstall the PawnIO driver?\n\n{PawnIoSharedWarning} If so, choose No.",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
            == DialogResult.Yes;

        bool needsAdmin = removePawnIo ||
                          ServiceInstaller.GetStatus() is not null ||
                          Autostart.GetExePath(AutostartScope.AllUsers) is not null;
        if (needsAdmin && !await RunMachineAction(ElevatedActions.RemoveMachineParts,
                removePawnIo ? ElevatedActions.WithPawnIo : null))
        {
            MessageBox.Show("Removal was cancelled or failed. Nothing else was changed.", AppInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Autostart.Disable(AutostartScope.CurrentUser);

        MessageBox.Show($"SysWarner has been removed from this PC.\n\nYou can now delete the program folder:\n{AppInfo.ExeDir}",
            AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        ExitApp();
    }

    private void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }

        using (_settingsForm = new SettingsForm(_settings))
        {
            if (_settingsForm.ShowDialog() == DialogResult.OK)
                SaveSettings(_settingsForm.Result); // applied only once it is saved
        }
        _settingsForm = null;
    }

    /// <summary>
    /// Saves next to the exe, then applies. If this account can't write there (e.g. a standard user and
    /// the folder is under Program Files), offers to save through UAC instead. Settings that can't be
    /// saved are discarded, so a non-admin can't change a protected install even temporarily.
    /// </summary>
    private void SaveSettings(AppSettings settings)
    {
        try
        {
            settings.Save();
            ApplySavedSettings();
            return;
        }
        catch (UnauthorizedAccessException)
        {
            // Fall through to the elevated save.
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not save settings: " + ex.Message + "\n\nThe settings were not changed.",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (MessageBox.Show(
                $"Your account can't write to the SysWarner folder:\n{AppInfo.ExeDir}\n\n" +
                "Save the settings with administrator rights?\n\n" +
                "(If you choose No, your changes are discarded.)",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        RunBusy(async () =>
        {
            string temp = Path.Combine(Path.GetTempPath(), $"SysWarner-settings-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(temp, settings.ToJson());
            try
            {
                if (await RunMachineAction(ElevatedActions.SaveSettings, temp))
                    ApplySavedSettings();
                else
                    MessageBox.Show("The settings were not saved, so nothing was changed.", AppInfo.Name,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                File.Delete(temp);
            }
        });
    }

    /// <summary>Uses exactly what is in the file now, so the running settings always match what was saved.</summary>
    private void ApplySavedSettings()
    {
        _settingsStamp = AppSettings.LastWriteUtc;
        _settings = AppSettings.Load();
        ProcessProtection.Apply(_settings.KeepRunning);
    }

    /// <summary>Settings are shared by everyone using this copy; pick up changes saved by another user.</summary>
    private void ReloadSettingsIfChanged()
    {
        var stamp = AppSettings.LastWriteUtc;
        if (stamp == _settingsStamp)
            return;
        _settingsStamp = stamp;
        _settings = AppSettings.Load();
        ProcessProtection.Apply(_settings.KeepRunning);
    }

    private static void OpenUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private void ExitApp()
    {
        _timer.Stop();
        _client.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Icon?.Dispose();
        _notifyIcon.Dispose();
        _popup?.Dispose();
        ExitThread();
    }
}
