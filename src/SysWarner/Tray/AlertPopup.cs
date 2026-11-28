using System.Media;

namespace SysWarner.Tray;

/// <summary>
/// Always-on-top warning box (bottom-right, bottom-center or screen center). Shown without stealing
/// focus, and still visible when Windows notifications are muted by Do Not Disturb / Focus.
/// Warning or critical style; the Dismiss button is available at once, after 10 seconds, or not at all
/// (<see cref="AlertAction"/>). The tray app hides it once every value is back to normal.
/// </summary>
internal sealed class AlertPopup : Form
{
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int LogicalWidth = 440;
    private const int LogicalMinHeight = 120;
    private const int ScreenMargin = 16;

    private readonly Label _title;
    private readonly Label _body;
    private readonly Button _dismiss;
    private static readonly Color WarningColor = Color.FromArgb(176, 32, 32);
    private static readonly Color CriticalColor = Color.FromArgb(110, 0, 0);
    private static readonly TimeSpan DismissDelay = TimeSpan.FromSeconds(10);

    private readonly System.Windows.Forms.Timer _countdown = new() { Interval = 250 };
    private PopupPosition _position = PopupPosition.BottomRight;
    private AlertAction _action = AlertAction.ShowAlert;
    private bool _showDismiss = true; // tracked here: Control.Visible reads false while the form is hidden
    private DateTime _dismissAllowedAt;
    private DateTime _warnedAt;
    private string _message = "";

    public AlertPopup()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(LogicalWidth, LogicalMinHeight); // height then follows the text (FitToContent)
        BackColor = WarningColor;
        ForeColor = Color.White;
        Padding = new Padding(14, 10, 14, 10);

        _title = new Label
        {
            Text = "⚠  SysWarner warning",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
        };
        _body = new Label
        {
            Font = new Font("Segoe UI", 10f),
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
        };
        _dismiss = new Button
        {
            Text = "Dismiss",
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
        };
        _dismiss.FlatAppearance.BorderColor = Color.White;
        _dismiss.Click += (_, _) => Hide(); // only clickable while enabled (see UpdateDismissButton)
        _countdown.Tick += (_, _) => UpdateDismissButton();

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_title, 0, 0);
        layout.Controls.Add(_body, 0, 1);
        layout.Controls.Add(_dismiss, 0, 2);
        Controls.Add(layout);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    /// <summary>Applies the position setting. Cheap to call on every tick.</summary>
    public void Configure(PopupPosition position)
    {
        if (position == _position)
            return;
        _position = position;
        if (Visible)
            Reposition();
    }

    /// <summary>Updates an open popup without a sound or moving it (e.g. new values, or critical ended).</summary>
    public void UpdateMessage(string message, AlertAction action, bool critical)
    {
        _message = message;
        ApplyMode(action, critical, restartDelay: false);
    }

    /// <summary>A new warning: shows the popup (if hidden) and plays a sound.</summary>
    public void ShowAlert(string message, AlertAction action, bool critical)
    {
        _warnedAt = DateTime.Now;
        _message = message;
        ApplyMode(action, critical, restartDelay: true);
        if (!Visible)
            Show();
        Reposition();
        (critical ? SystemSounds.Hand : SystemSounds.Exclamation).Play();
    }

    private void ApplyMode(AlertAction action, bool critical, bool restartDelay)
    {
        _title.Text = critical ? "⛔  SysWarner CRITICAL" : "⚠  SysWarner warning";
        BackColor = critical ? CriticalColor : WarningColor;

        // A new delayed-dismiss alert (or switching to that mode) starts the 10-second wait.
        if (action == AlertAction.DelayedDismiss && (restartDelay || _action != AlertAction.DelayedDismiss))
            _dismissAllowedAt = DateTime.Now + DismissDelay;
        _action = action;
        _showDismiss = action != AlertAction.NoDismiss;
        _dismiss.Visible = _showDismiss;
        UpdateDismissButton();

        string text = $"{_message}\n\n{_warnedAt:T}";
        if (action == AlertAction.NoDismiss)
            text += "\nCloses by itself when the values are back to normal.";
        if (_body.Text != text)
            _body.Text = text;
        FitToContent();
    }

    private void UpdateDismissButton()
    {
        if (_action != AlertAction.DelayedDismiss)
        {
            _countdown.Stop();
            _dismiss.Enabled = true;
            _dismiss.Text = "Dismiss";
            return;
        }
        int secondsLeft = (int)Math.Ceiling((_dismissAllowedAt - DateTime.Now).TotalSeconds);
        _dismiss.Enabled = secondsLeft <= 0;
        _dismiss.Text = secondsLeft <= 0 ? "Dismiss" : $"Dismiss ({secondsLeft})";
        if (secondsLeft <= 0)
            _countdown.Stop();
        else if (!_countdown.Enabled)
            _countdown.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _countdown.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e); // DPI scaling is applied here, so measure and position afterwards
        FitToContent();
        Reposition();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Visible)
            Reposition(); // keep it inside the screen and anchored to its corner/center as it grows
    }

    /// <summary>Makes the popup tall enough for its text (one line per high value), up to the screen height.</summary>
    private void FitToContent()
    {
        int bodyWidth = ClientSize.Width - Padding.Horizontal - _body.Margin.Horizontal;
        int bodyHeight = _body.GetPreferredSize(new Size(bodyWidth, 0)).Height;
        int height = Padding.Vertical
                     + _title.GetPreferredSize(Size.Empty).Height + _title.Margin.Vertical
                     + bodyHeight + _body.Margin.Vertical
                     + (_showDismiss ? _dismiss.GetPreferredSize(Size.Empty).Height + _dismiss.Margin.Vertical : 0)
                     + _body.Font.Height / 2; // a little slack against rounding

        var area = (Screen.PrimaryScreen ?? Screen.FromControl(this)).WorkingArea;
        int max = area.Height - 2 * LogicalToDeviceUnits(ScreenMargin);
        height = Math.Clamp(height, LogicalToDeviceUnits(LogicalMinHeight), max);
        if (ClientSize.Height != height)
            ClientSize = new Size(ClientSize.Width, height);
    }

    private void Reposition()
    {
        int margin = LogicalToDeviceUnits(ScreenMargin);
        var area = (Screen.PrimaryScreen ?? Screen.FromControl(this)).WorkingArea;
        int centerX = area.Left + (area.Width - Width) / 2;
        Location = _position switch
        {
            PopupPosition.BottomCenter => new Point(centerX, area.Bottom - Height - margin),
            PopupPosition.ScreenCenter => new Point(centerX, area.Top + (area.Height - Height) / 2),
            _ => new Point(area.Right - Width - margin, area.Bottom - Height - margin),
        };
    }
}
