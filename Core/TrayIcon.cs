using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Vitals.Core;

/// <summary>
/// Lightweight notification-area presence for startup mode. Clicking the icon
/// opens the window; the context menu offers Open and Exit.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    static bool _winFormsReady;

    readonly Forms.NotifyIcon _icon;
    readonly Action _open;
    readonly Action _exit;
    readonly Action _openAntivirus;
    readonly Drawing.Icon _appIcon;
    readonly bool _ownsIcon;
    readonly Drawing.Font _menuFont;

    Forms.ContextMenuStrip _menu;
    Action _balloonAction;
    bool _hinted;

    public TrayIcon(Action open, Action exit, Action openAntivirus = null)
    {
        _open = open;
        _exit = exit;
        _openAntivirus = openAntivirus;

        InitWinForms();
        _menuFont = new Drawing.Font("Segoe UI", 9.5f);

        _appIcon = LoadAppIcon(out _ownsIcon);
        _menu = BuildMenu();

        _icon = new Forms.NotifyIcon
        {
            Text = "Vitals — Smart PC Care",
            Icon = _appIcon,
            ContextMenuStrip = _menu,
            Visible = true
        };

        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _open();
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            var action = _balloonAction;
            _balloonAction = null;
            action?.Invoke();
        };
    }

    /// <summary>
    /// One calm notification-area notice. Only used for real findings from
    /// automatic checks; clicking it runs the supplied action.
    /// </summary>
    public void Notify(string title, string text, Action onClick = null)
    {
        try
        {
            _balloonAction = onClick;
            _icon.ShowBalloonTip(6500, Clip(title, 63), Clip(text, 250), Forms.ToolTipIcon.None);
        }
        catch { }
    }

    static string Clip(string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string clean = text.Trim().Replace("\r", " ").Replace("\n", " ");
        return clean.Length <= max ? clean : clean.Substring(0, max - 1) + "…";
    }

    public void Restyle()
    {
        var old = _menu;
        _menu = BuildMenu();
        _icon.ContextMenuStrip = _menu;
        old?.Dispose();
    }

    /// <summary>One gentle hint the first time the window is tucked away.</summary>
    public void Hint()
    {
        if (_hinted) return;
        _hinted = true;

        try
        {
            _icon.ShowBalloonTip(2600, "Vitals is still running",
                "Open it any time from the notification area.", Forms.ToolTipIcon.None);
        }
        catch { }
    }

    Forms.ContextMenuStrip BuildMenu()
    {
        bool light = ThemeManager.IsLight;
        var bg = light ? Drawing.Color.FromArgb(252, 253, 255) : Drawing.Color.FromArgb(17, 22, 31);
        var fg = light ? Drawing.Color.FromArgb(17, 21, 28) : Drawing.Color.FromArgb(237, 241, 249);
        var accent = ToDrawing(ThemeManager.Current.ColorA);

        var menu = new Forms.ContextMenuStrip
        {
            BackColor = bg,
            ForeColor = fg,
            ShowImageMargin = false,
            Font = _menuFont,
            Renderer = new Forms.ToolStripProfessionalRenderer(new TrayColors(light, accent))
            {
                RoundedEdges = false
            }
        };

        if (_openAntivirus != null)
        {
            var antivirus = new Forms.ToolStripMenuItem("Open Antivirus")
            {
                Padding = new Forms.Padding(8, 4, 8, 4)
            };
            antivirus.Click += (_, _) => _openAntivirus();
            menu.Items.Add(antivirus);
        }

        var open = new Forms.ToolStripMenuItem("Open Vitals")
        {
            Padding = new Forms.Padding(8, 4, 8, 4)
        };
        open.Click += (_, _) => _open();

        var status = new Forms.ToolStripMenuItem("Install watch: on")
        {
            Enabled = false,
            Padding = new Forms.Padding(8, 3, 8, 3)
        };
        try { status.Text = InstallWatcher.StatusShort; } catch { }

        var intrusion = new Forms.ToolStripMenuItem("Intrusion watch: on")
        {
            Enabled = false,
            Padding = new Forms.Padding(8, 3, 8, 3)
        };
        try { intrusion.Text = IntrusionWatcher.StatusShort; } catch { }

        menu.Opening += (_, _) =>
        {
            try { status.Text = InstallWatcher.StatusShort; } catch { }
            try { intrusion.Text = IntrusionWatcher.StatusShort; } catch { }
        };

        var exit = new Forms.ToolStripMenuItem("Exit Vitals")
        {
            Padding = new Forms.Padding(8, 4, 8, 4)
        };
        exit.Click += (_, _) => _exit();

        menu.Items.Add(open);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(status);
        menu.Items.Add(intrusion);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exit);

        return menu;
    }

    static void InitWinForms()
    {
        if (_winFormsReady) return;
        _winFormsReady = true;

        try { Forms.Application.EnableVisualStyles(); } catch { }
        try { Forms.Application.SetCompatibleTextRenderingDefault(false); } catch { }
    }

    static Drawing.Icon LoadAppIcon(out bool ownsIcon)
    {
        ownsIcon = false;

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var icon = Drawing.Icon.ExtractAssociatedIcon(exe);
                if (icon != null)
                {
                    ownsIcon = true;
                    return icon;
                }
            }
        }
        catch { }

        return Drawing.SystemIcons.Application;
    }

    static Drawing.Color ToDrawing(System.Windows.Media.Color color) =>
        Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);

    public void Dispose()
    {
        try
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
        catch { }

        _menu?.Dispose();
        if (_ownsIcon) _appIcon?.Dispose();
        _menuFont?.Dispose();
    }

    sealed class TrayColors : Forms.ProfessionalColorTable
    {
        readonly Drawing.Color _bg;
        readonly Drawing.Color _hover;
        readonly Drawing.Color _border;
        readonly Drawing.Color _accent;

        public TrayColors(bool light, Drawing.Color accent)
        {
            _accent = Drawing.Color.FromArgb(180, accent.R, accent.G, accent.B);
            _bg = light ? Drawing.Color.FromArgb(252, 253, 255) : Drawing.Color.FromArgb(17, 22, 31);
            _hover = light ? Drawing.Color.FromArgb(231, 236, 245) : Drawing.Color.FromArgb(28, 35, 48);
            _border = light ? Drawing.Color.FromArgb(211, 220, 234) : Drawing.Color.FromArgb(37, 46, 61);
        }

        public override Drawing.Color ToolStripDropDownBackground => _bg;
        public override Drawing.Color ImageMarginGradientBegin => _bg;
        public override Drawing.Color ImageMarginGradientMiddle => _bg;
        public override Drawing.Color ImageMarginGradientEnd => _bg;
        public override Drawing.Color MenuBorder => _border;
        public override Drawing.Color MenuItemBorder => _accent;
        public override Drawing.Color MenuItemSelected => _hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => _hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => _hover;
        public override Drawing.Color SeparatorDark => _border;
        public override Drawing.Color SeparatorLight => _bg;
        public override Drawing.Color ToolStripBorder => _border;
        public override Drawing.Color ToolStripGradientBegin => _bg;
        public override Drawing.Color ToolStripGradientMiddle => _bg;
        public override Drawing.Color ToolStripGradientEnd => _bg;
    }
}
