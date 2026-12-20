using SysWarner.Setup;

namespace SysWarner.Tray;

internal sealed class SettingsForm : Form
{
    private sealed record MetricRow(string Name, CheckBox On, NumericUpDown Warning, NumericUpDown Critical);

    private readonly MetricRow _cpu, _gpu, _ramUsage, _ramTemp, _drive, _hdd;
    private readonly NumericUpDown _sustain, _repeat;
    private readonly ComboBox _warningAction, _criticalAction, _position;
    private readonly CheckBox _notification, _hint, _hideExit, _keepRunning;
    private bool _hideExitChoice; // the user's own choice; the box shows ticked while Keep running is on

    public AppSettings Result { get; }

    public SettingsForm(AppSettings current)
    {
        Result = current.Clone();

        // All sizes below are for 100 % (96 DPI). With layout suspended while the window is built,
        // ResumeLayout scales everything to the screen's DPI in one go (the same pattern the designer uses).
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;

        Text = $"{AppInfo.Name} v{AppInfo.Version} settings";
        Icon = AppIcon.Value;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        // Columns: name | warning | critical | unit
        var grid = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Top };

        grid.Controls.Add(Caption("Warn when a value reaches:"));
        grid.Controls.Add(Header("Warning"));
        grid.Controls.Add(Header("Critical"));
        grid.Controls.Add(Caption(""));

        var r = Result;
        _cpu = AddMetric(grid, "CPU temperature", r.CpuTempEnabled, 40, 110, r.CpuTempWarningC, r.CpuTempCriticalC, "°C");
        _gpu = AddMetric(grid, "GPU temperature", r.GpuTempEnabled, 40, 110, r.GpuTempWarningC, r.GpuTempCriticalC, "°C");
        _ramUsage = AddMetric(grid, "RAM usage", r.RamUsageEnabled, 50, 100, r.RamUsageWarningPercent, r.RamUsageCriticalPercent, "%");
        _ramTemp = AddMetric(grid, "RAM temperature (if sensor exists)", r.RamTempEnabled, 30, 100, r.RamTempWarningC, r.RamTempCriticalC, "°C");
        _drive = AddMetric(grid, "SSD/NVMe drive temperature", r.DriveTempEnabled, 30, 90, r.DriveTempWarningC, r.DriveTempCriticalC, "°C");
        _hdd = AddMetric(grid, "Hard disk (HDD) temperature", r.HddTempEnabled, 25, 80, r.HddTempWarningC, r.HddTempCriticalC, "°C");
        var hddNote = Caption("Sleeping hard disks are skipped, not woken up, and show as asleep.");
        hddNote.ForeColor = SystemColors.GrayText;
        hddNote.Margin = new Padding(23, 0, 3, 10);
        AddWide(grid, hddNote, 4);

        _sustain = Number(0, 600, r.SustainSeconds);
        AddSetting(grid, "Only warn after it stays high for", _sustain, "seconds");

        _repeat = Number(0, 240, r.RepeatMinutes);
        AddSetting(grid, "Repeat the warning while still high every", _repeat, "minutes (0 = once)");

        _warningAction = Choice(ActionNames, (int)r.WarningAction);
        AddSetting(grid, "Warning action", _warningAction);

        _criticalAction = Choice(ActionNames, (int)r.CriticalAction);
        AddSetting(grid, "Critical action", _criticalAction);

        _position = Choice(PositionNames, (int)r.PopupPosition);
        AddSetting(grid, "Popup position", _position);

        _notification = Check("Show a Windows notification instead of the alert popup", r.NotificationInsteadOfPopup);
        // Actions and position only apply to the popup.
        void UpdatePopupOptions() =>
            _warningAction.Enabled = _criticalAction.Enabled = _position.Enabled = !_notification.Checked;
        _notification.CheckedChanged += (_, _) => UpdatePopupOptions();
        UpdatePopupOptions();
        var notificationNote = Caption("Notifications can always be closed, and Do Not Disturb / Focus can hide them.");
        notificationNote.ForeColor = SystemColors.GrayText;
        notificationNote.Margin = new Padding(23, 0, 3, 6);
        _hint = Check("Remind me at startup if the service or PawnIO driver isn't installed", r.ShowServiceHint);
        AddWide(grid, _notification, 4);
        AddWide(grid, notificationNote, 4);
        AddWide(grid, _hint, 4);
        _hideExit = Check("Hide the Exit item in the tray menu", r.HideExitMenuItem);
        _hideExitChoice = r.HideExitMenuItem;
        _hideExit.CheckedChanged += (_, _) =>
        {
            if (_hideExit.Enabled)
                _hideExitChoice = _hideExit.Checked;
        };
        AddWide(grid, _hideExit, 4);

        _keepRunning = Check("Keep SysWarner running for every user (start it at login, restart it if closed)", r.KeepRunning);
        var keepNote = Caption("Needs the SysWarner service. Standard users can't end SysWarner in Task Manager.");
        keepNote.ForeColor = SystemColors.GrayText;
        keepNote.Margin = new Padding(23, 0, 3, 6);
        void UpdateExitOption()
        {
            _hideExit.Enabled = !_keepRunning.Checked;
            _hideExit.Checked = _keepRunning.Checked || _hideExitChoice;
        }
        _keepRunning.CheckedChanged += (_, _) => UpdateExitOption();
        UpdateExitOption();
        AddWide(grid, _keepRunning, 4);
        AddWide(grid, keepNote, 4);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        ok.Click += (_, _) =>
        {
            if (!Validate(out string problem))
            {
                MessageBox.Show(problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None; // keep the window open
                return;
            }
            bool keepTurnedOn = _keepRunning.Checked && !current.KeepRunning;
            bool hideExitTurnedOn = _hideExitChoice && !current.HideExitMenuItem;
            if ((keepTurnedOn || hideExitTurnedOn) && !ConfirmLockDown(checkService: keepTurnedOn))
            {
                DialogResult = DialogResult.None;
                return;
            }
            Apply();
        };
        AcceptButton = ok;
        CancelButton = cancel;

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Top,
            Padding = new Padding(0, 10, 0, 0),
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        var outer = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        outer.Controls.Add(grid);
        outer.Controls.Add(buttons);
        Controls.Add(outer);
        ResumeLayout(false);
        PerformLayout();
    }

    private MetricRow[] Rows => [_cpu, _gpu, _ramUsage, _ramTemp, _drive, _hdd];

    /// <summary>The critical limit must be above the warning limit (checked for enabled values only).</summary>
    private bool Validate(out string problem)
    {
        var bad = Rows.Where(row => row.On.Checked && row.Critical.Value <= row.Warning.Value).Select(row => row.Name).ToList();
        problem = "The critical limit must be higher than the warning limit for:\n\n• " + string.Join("\n• ", bad);
        return bad.Count == 0;
    }

    private void Apply()
    {
        var r = Result;
        (r.CpuTempEnabled, r.CpuTempWarningC, r.CpuTempCriticalC) = Read(_cpu);
        (r.GpuTempEnabled, r.GpuTempWarningC, r.GpuTempCriticalC) = Read(_gpu);
        (r.RamUsageEnabled, r.RamUsageWarningPercent, r.RamUsageCriticalPercent) = Read(_ramUsage);
        (r.RamTempEnabled, r.RamTempWarningC, r.RamTempCriticalC) = Read(_ramTemp);
        (r.DriveTempEnabled, r.DriveTempWarningC, r.DriveTempCriticalC) = Read(_drive);
        (r.HddTempEnabled, r.HddTempWarningC, r.HddTempCriticalC) = Read(_hdd);
        r.SustainSeconds = (int)_sustain.Value;
        r.RepeatMinutes = (int)_repeat.Value;
        r.WarningAction = (AlertAction)_warningAction.SelectedIndex;
        r.CriticalAction = (AlertAction)_criticalAction.SelectedIndex;
        r.PopupPosition = (PopupPosition)_position.SelectedIndex;
        r.NotificationInsteadOfPopup = _notification.Checked;
        r.ShowServiceHint = _hint.Checked;
        r.HideExitMenuItem = _hideExitChoice;
        r.KeepRunning = _keepRunning.Checked;
    }

    /// <summary>
    /// Keep running needs the service, and both Keep running and Hide Exit only hold if non-admins can't
    /// change the program folder (settings file, exe). Warns about whatever is missing. True = save.
    /// </summary>
    private bool ConfirmLockDown(bool checkService)
    {
        var problems = new List<string>();

        if (checkService)
        {
            string? servicePath = ServiceInstaller.GetInstalledExePath();
            var status = ServiceInstaller.GetStatus();
            if (status is null)
                problems.Add("The SysWarner service isn't installed, so nothing will start or restart SysWarner.\n" +
                             "Install it from the tray menu: SysWarner service → Install service from this folder.");
            else if (!AppInfo.SamePath(servicePath, AppInfo.ExePath))
                problems.Add("The SysWarner service is installed from another folder, so it reads that folder's settings.\n" +
                             "Reinstall it from the tray menu: SysWarner service → Reinstall service from this folder.");
            else if (status != System.ServiceProcess.ServiceControllerStatus.Running)
                problems.Add("The SysWarner service isn't running.\n" +
                             "Start it from the tray menu: SysWarner service → Start.");
        }

        bool folderOpen;
        try
        {
            folderOpen = FolderSecurity.FindNonAdminWriteAccess(AppInfo.ExePath).Count > 0;
        }
        catch (Exception)
        {
            folderOpen = false; // can't tell: don't warn
        }
        if (folderOpen)
            problems.Add("Users who aren't administrators can change SysWarner's program and settings in this folder:\n" +
                         AppInfo.ExeDir + "\n" +
                         "So they could turn this option off again.\n" +
                         "Move SysWarner to a folder only administrators can change, such as C:\\Program Files\\SysWarner.");

        if (problems.Count == 0)
            return true;
        string text = "This setting won't be fully effective:\n\n• " + string.Join("\n\n• ", problems) + "\n\nSave anyway?";
        return MessageBox.Show(text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    private static (bool, int, int) Read(MetricRow row) => (row.On.Checked, (int)row.Warning.Value, (int)row.Critical.Value);

    // Same order as the AlertAction and PopupPosition enums.
    private static readonly string[] ActionNames =
        ["Show alert", "Alert with delayed dismiss button", "Alert with no dismiss button"];
    private static readonly string[] PositionNames = ["Bottom-right corner", "Bottom center", "Center of screen"];

    private static MetricRow AddMetric(TableLayoutPanel grid, string name, bool enabled, int min, int max,
        int warning, int critical, string unit)
    {
        var on = Check(name, enabled);
        var warn = Number(min, max, warning);
        var crit = Number(min, max, critical);
        on.CheckedChanged += (_, _) => warn.Enabled = crit.Enabled = on.Checked;
        warn.Enabled = crit.Enabled = enabled;
        grid.Controls.Add(on);
        grid.Controls.Add(warn);
        grid.Controls.Add(crit);
        grid.Controls.Add(Caption(unit));
        return new MetricRow(name, on, warn, crit);
    }

    /// <summary>A label, then a control spanning the warning/critical columns, then an optional unit.</summary>
    private static void AddSetting(TableLayoutPanel grid, string label, Control control, string? unit = null)
    {
        grid.Controls.Add(Caption(label));
        grid.Controls.Add(control);
        if (unit is null)
        {
            grid.SetColumnSpan(control, 3);
            return;
        }
        var unitLabel = Caption(unit);
        grid.Controls.Add(unitLabel);
        grid.SetColumnSpan(unitLabel, 2);
    }

    private static void AddWide(TableLayoutPanel grid, Control control, int span)
    {
        grid.Controls.Add(control);
        grid.SetColumnSpan(control, span);
    }

    private static CheckBox Check(string text, bool value) =>
        new() { Text = text, Checked = value, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6) };

    private static Label Caption(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6) };

    private static Label Header(string text)
    {
        var label = Caption(text);
        label.Font = new Font(label.Font, FontStyle.Bold);
        return label;
    }

    private static NumericUpDown Number(int min, int max, int value) =>
        new() { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Width = 70, Anchor = AnchorStyles.Left };

    private static ComboBox Choice(string[] items, int selected)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250, Anchor = AnchorStyles.Left };
        box.Items.AddRange(items);
        box.SelectedIndex = Math.Clamp(selected, 0, items.Length - 1);
        return box;
    }
}
