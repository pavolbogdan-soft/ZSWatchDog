using System.Runtime.InteropServices;
using Microsoft.Win32;
using ZSWatchDog.Models;

namespace ZSWatchDog.UI;

/// <summary>
/// Colours of one theme. Every window takes its colours from <see cref="Theme.Current"/>; when the palette changes
/// (<see cref="Theme.Changed"/>), open windows restyle themselves.
/// </summary>
internal sealed record ThemePalette(
    string Name,
    bool IsDark,
    Color Background,          // window background (forms, widget)
    Color Surface,             // cards, lists, input fields, info bubble
    Color SurfaceAlt,          // every other list row, list headers
    Color Hover,               // hovered row or button
    Color Selection,           // selected list row
    Color Border,              // outlines of cards, lists, inputs and buttons
    Color Separator,           // thin lines inside a card or list
    Color Foreground,          // main text
    Color DimForeground,       // secondary text: labels, hints, column headers
    Color DisabledForeground,  // disabled controls, targets without a connection
    Color Accent,              // focus, primary button, checked check box
    Color AccentForeground,    // text on the accent colour
    Color Button,              // ordinary button
    Color Warning,             // warnings in text (history switched off, ...)
    Color RouteThrough,        // target goes through the Zscaler tunnel
    Color RouteIntercepted,    // Zscaler intercepted the connection on the PC
    Color RouteOutside,        // target bypasses Zscaler
    Color RouteUndetermined,   // route could not be determined
    Color StatusRed,           // Zscaler active
    Color StatusYellow,        // Zscaler partly active
    Color StatusGreen,         // Zscaler off
    Color StatusUnknown)       // state not known yet
{
    /// <summary>Dark theme, taken from the floating widget's info bubble.</summary>
    public static ThemePalette Dark { get; } = new(
        Name: "Dark",
        IsDark: true,
        Background: Color.FromArgb(32, 32, 36),
        Surface: Color.FromArgb(38, 38, 44),
        SurfaceAlt: Color.FromArgb(44, 44, 51),
        Hover: Color.FromArgb(55, 55, 62),
        Selection: Color.FromArgb(46, 68, 104),
        Border: Color.FromArgb(78, 78, 90),
        Separator: Color.FromArgb(62, 62, 72),
        Foreground: Color.FromArgb(238, 238, 240),
        DimForeground: Color.FromArgb(160, 160, 168),
        DisabledForeground: Color.FromArgb(112, 112, 120),
        Accent: Color.FromArgb(72, 132, 228),
        AccentForeground: Color.White,
        Button: Color.FromArgb(50, 50, 58),
        Warning: Color.FromArgb(240, 170, 70),
        RouteThrough: Color.Crimson,
        RouteIntercepted: Color.MediumOrchid,
        RouteOutside: Color.LimeGreen,
        RouteUndetermined: Color.DarkOrange,
        StatusRed: Color.Crimson,
        StatusYellow: Color.Gold,
        StatusGreen: Color.LimeGreen,
        StatusUnknown: Color.Gray);

    /// <summary>
    /// Light theme in the style of Windows 11 light mode. The state colours are darker than in the dark theme,
    /// so they stay readable as text on a white background.
    /// </summary>
    public static ThemePalette Light { get; } = new(
        Name: "Light",
        IsDark: false,
        Background: Color.FromArgb(243, 243, 246),
        Surface: Color.White,
        SurfaceAlt: Color.FromArgb(247, 247, 250),
        Hover: Color.FromArgb(230, 230, 236),
        Selection: Color.FromArgb(204, 225, 255),
        Border: Color.FromArgb(200, 200, 210),
        Separator: Color.FromArgb(226, 226, 232),
        Foreground: Color.FromArgb(28, 28, 32),
        DimForeground: Color.FromArgb(96, 96, 106),
        DisabledForeground: Color.FromArgb(150, 150, 158),
        Accent: Color.FromArgb(0, 103, 192),
        AccentForeground: Color.White,
        Button: Color.FromArgb(251, 251, 253),
        Warning: Color.FromArgb(176, 96, 0),
        RouteThrough: Color.FromArgb(200, 30, 50),
        RouteIntercepted: Color.FromArgb(140, 60, 180),
        RouteOutside: Color.FromArgb(24, 135, 56),
        RouteUndetermined: Color.FromArgb(206, 104, 0),
        StatusRed: Color.FromArgb(200, 30, 50),
        StatusYellow: Color.FromArgb(196, 146, 0),
        StatusGreen: Color.FromArgb(24, 135, 56),
        StatusUnknown: Color.FromArgb(128, 128, 136));

    /// <summary>Colour of a target's route: red = Zscaler sees the traffic, green = it bypasses Zscaler.</summary>
    public Color RouteColor(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => RouteThrough,
        TargetRoute.OutsideTunnel => RouteOutside,
        TargetRoute.Intercepted => RouteIntercepted,
        _ => RouteUndetermined,
    };

    /// <summary>Colour of the Zscaler state, the same as the tray icon.</summary>
    public Color StatusColor(ZscalerStatus? status) => status switch
    {
        ZscalerStatus.Red => StatusRed,
        ZscalerStatus.Yellow => StatusYellow,
        ZscalerStatus.Green => StatusGreen,
        _ => StatusUnknown,
    };
}

/// <summary>
/// The app's global look: palette, fonts, spacing, and helpers that style standard WinForms controls
/// (buttons, inputs, lists, menus, tooltips) the same way in every window.
/// </summary>
/// <remarks>
/// Rules of the look (from the info bubble):
/// <list type="bullet">
/// <item>Window background <see cref="ThemePalette.Background"/>, content on <see cref="ThemePalette.Surface"/> cards
/// with a 1 px <see cref="ThemePalette.Border"/> and <see cref="Radius"/> rounded corners.</item>
/// <item>State is a coloured stripe on the left or a dot / pill badge, never a coloured background of a whole row.</item>
/// <item>Section headings are small UPPERCASE semibold text in <see cref="ThemePalette.DimForeground"/>.</item>
/// <item>Spacing: <see cref="Padding"/> inside cards, <see cref="Gap"/> between blocks, <see cref="SmallGap"/> between lines.</item>
/// <item>Buttons are flat; the main action of a dialog uses the accent colour.</item>
/// </list>
/// </remarks>
internal static class Theme
{
    public const string FontFamilyName = "Segoe UI";

    // Spacing in logical pixels (96 DPI).
    public const int Padding = 12;
    public const int Gap = 8;
    public const int SmallGap = 3;
    public const int Radius = 8;
    public const int Stripe = 4;
    public const int RowHeight = 24;

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static SynchronizationContext? _uiContext;
    private static bool _watchingSystem;

    /// <summary>Theme chosen by the user (<see cref="AppConfig.Theme"/>).</summary>
    public static AppTheme Mode { get; private set; } = AppTheme.Dark;

    /// <summary>Current palette, resolved from <see cref="Mode"/> (and the Windows setting for <see cref="AppTheme.System"/>).</summary>
    public static ThemePalette Current { get; private set; } = ThemePalette.Dark;

    /// <summary>
    /// Raised on the UI thread after <see cref="Current"/> changed: the user picked another theme, or Windows switched
    /// between light and dark while <see cref="Mode"/> is <see cref="AppTheme.System"/>.
    /// </summary>
    public static event EventHandler? Changed;

    /// <summary>Sets the theme; must be called on the UI thread (the first call also starts watching the Windows setting).</summary>
    public static void SetMode(AppTheme mode)
    {
        StartWatchingSystem();
        Mode = mode;
        Refresh();
    }

    /// <summary>Stops watching the Windows setting (static SystemEvents handlers must be removed on exit).</summary>
    public static void StopWatchingSystem()
    {
        if (_watchingSystem)
        {
            _watchingSystem = false;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
    }

    /// <summary>The palette a theme stands for at this moment.</summary>
    public static ThemePalette Resolve(AppTheme mode) => mode switch
    {
        AppTheme.Dark => ThemePalette.Dark,
        AppTheme.Light => ThemePalette.Light,
        _ => SystemUsesDarkMode() ? ThemePalette.Dark : ThemePalette.Light,
    };

    /// <summary>
    /// Whether Windows is set to dark app mode (Settings → Personalization → Colors → "Choose your app mode").
    /// Missing value (older Windows) means light.
    /// </summary>
    public static bool SystemUsesDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps <paramref name="form"/> in the current theme: on <see cref="Changed"/> it is styled again by
    /// <see cref="Apply"/> and <paramref name="refresh"/> rebuilds content that holds palette colours
    /// (list rows with accents, cards). The subscription ends when the form is disposed.
    /// </summary>
    public static void Follow(Form form, Action? refresh = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        EventHandler handler = (_, _) =>
        {
            if (form.IsDisposed)
            {
                return;
            }

            form.SuspendLayout();
            try
            {
                Apply(form);
                refresh?.Invoke();
            }
            finally
            {
                form.ResumeLayout();
            }

            form.Invalidate(true);
        };
        Changed += handler;
        form.Disposed += (_, _) => Changed -= handler;
    }

    private static void StartWatchingSystem()
    {
        if (_watchingSystem)
        {
            return;
        }

        // SystemEvents raise their events on their own thread; the windows must be touched on the UI thread.
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _watchingSystem = true;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Switching the app mode in Windows arrives as category General ("ImmersiveColorSet").
        if (Mode == AppTheme.System && e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color
                or UserPreferenceCategory.VisualStyle)
        {
            _uiContext?.Post(_ => Refresh(), null);
        }
    }

    private static void Refresh()
    {
        ThemePalette palette = Resolve(Mode);
        if (ReferenceEquals(palette, Current))
        {
            return;
        }

        Current = palette;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // Shared for the life of the app: never dispose these.
    public static Font TitleFont { get; } = new("Segoe UI Semibold", 10.5F);
    public static Font TextFont { get; } = new(FontFamilyName, 9F);
    public static Font SmallFont { get; } = new(FontFamilyName, 8.25F);
    public static Font SectionFont { get; } = new("Segoe UI Semibold", 7.5F);
    public static Font MonoFont { get; } = new("Consolas", 9.5F);

    /// <summary>
    /// Styles a form and every control in it; call at the end of the form's constructor. It can be called again
    /// after the palette changed (see <see cref="Follow"/>).
    /// </summary>
    public static void Apply(Form form)
    {
        ArgumentNullException.ThrowIfNull(form);
        ThemePalette p = Current;
        form.BackColor = p.Background;
        form.ForeColor = p.Foreground;
        form.Font = TextFont;
        if (form.IsHandleCreated)
        {
            UseDarkTitleBar(form.Handle, p.IsDark);
        }

        if (Hook(form, "titlebar"))
        {
            form.HandleCreated += (_, _) => UseDarkTitleBar(form.Handle, Current.IsDark);
        }

        ApplyChildren(form);
        if (form.AcceptButton is Button accept)
        {
            StylePrimary(accept);
        }
    }

    private static void ApplyChildren(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            ApplyControl(control);
            if (control is not NumericUpDown and not ThemedComboBox)
            {
                ApplyChildren(control);
            }
        }
    }

    private static void ApplyControl(Control control)
    {
        ThemePalette p = Current;
        switch (control)
        {
            case Button button:
                StyleButton(button);
                break;
            case CheckBox check:
                check.FlatStyle = FlatStyle.Flat;
                check.FlatAppearance.BorderColor = p.Border;
                check.FlatAppearance.CheckedBackColor = p.Accent;
                check.FlatAppearance.MouseOverBackColor = p.Hover;
                check.BackColor = p.Background;
                check.ForeColor = p.Foreground;
                break;
            case NumericUpDown number:
                StyleNumeric(number);
                break;
            case TextBox text:
                text.BackColor = p.Surface;
                text.ForeColor = p.Foreground;
                text.BorderStyle = text.Parent?.Tag as string == FrameTag ? BorderStyle.None : BorderStyle.FixedSingle;
                UseDarkScrollBars(text);
                break;
            case ThemedListView list:
                list.ApplyTheme();
                break;
            case ThemedComboBox combo:
                combo.ApplyTheme();
                break;
            case InfoCardView card:
                card.BackColor = p.Background;
                card.Invalidate();
                break;
            case Label label:
                // Section and hint labels are dim, warnings in the warning colour.
                label.ForeColor = (label.Tag as string) switch
                {
                    SectionTag => p.DimForeground,
                    WarningTag => p.Warning,
                    _ => p.Foreground,
                };
                label.BackColor = Color.Transparent;
                break;
            case SplitContainer split:
                split.BackColor = p.Background;
                split.Panel1.BackColor = p.Background;
                split.Panel2.BackColor = p.Background;
                break;
            case Panel or TableLayoutPanel or FlowLayoutPanel:
                control.BackColor = control.Tag as string == FrameTag ? p.Border : p.Background;

                control.ForeColor = p.Foreground;
                break;
        }
    }

    private const string SectionTag = "theme:section";
    private const string WarningTag = "theme:warning";
    private const string FrameTag = "theme:frame";
    private const string HookedTag = "theme:hooked";

    /// <summary>Controls that already have a handler of the given kind (handlers must not pile up on restyling).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, HashSet<string>> Hooks = new();

    /// <summary>True the first time <paramref name="kind"/> is hooked on <paramref name="control"/>.</summary>
    private static bool Hook(Control control, string kind) => Hooks.GetOrCreateValue(control).Add(kind);

    /// <summary>Text in the warning colour (history switched off, ...); keeps that colour when the theme changes.</summary>
    public static void MarkWarning(Label label)
    {
        ArgumentNullException.ThrowIfNull(label);
        label.Tag = WarningTag;
        label.ForeColor = Current.Warning;
    }

    /// <summary>Small UPPERCASE heading of a block, like "DÔVOD ZARADENIA" in the info bubble.</summary>
    public static Label CreateSectionLabel(string text, Padding? margin = null) => new()
    {
        Text = text.ToUpperInvariant(),
        Tag = SectionTag,
        AutoSize = true,
        Font = SectionFont,
        ForeColor = Current.DimForeground,
        Margin = margin ?? new Padding(3, Gap + 4, 3, SmallGap + 1),
    };

    /// <summary>Label in front of an input (filters, settings rows) in the dim colour.</summary>
    public static Label CreateFieldLabel(string text, Padding? margin = null) => new()
    {
        Text = text,
        Tag = SectionTag,
        AutoSize = true,
        ForeColor = Current.DimForeground,
        Margin = margin ?? new Padding(3, 7, 3, 3),
    };

    /// <summary>Secondary text (hints, footers) in the small dim font.</summary>
    public static Label CreateHintLabel(string text = "") => new()
    {
        Text = text,
        Tag = SectionTag,
        AutoSize = true,
        Font = SmallFont,
        ForeColor = Current.DimForeground,
    };

    /// <summary>
    /// Wraps <paramref name="content"/> in a 1 px <see cref="ThemePalette.Border"/> frame (lists and text boxes have no
    /// themeable border of their own). The frame takes over the content's Dock and Margin.
    /// </summary>
    public static Panel Frame(Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var frame = new Panel
        {
            Tag = FrameTag,
            Dock = content.Dock == DockStyle.None ? DockStyle.Fill : content.Dock,
            Margin = content.Margin,
            Padding = new Padding(1),
            BackColor = Current.Border,
        };
        content.Dock = DockStyle.Fill;
        content.Margin = System.Windows.Forms.Padding.Empty;
        if (content is TextBox box)
        {
            box.BorderStyle = BorderStyle.None;
        }

        frame.Controls.Add(content);
        return frame;
    }

    public static void StyleButton(Button button)
    {
        ArgumentNullException.ThrowIfNull(button);
        ThemePalette p = Current;
        bool primary = button.Tag as string == PrimaryTag;
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.BackColor = primary ? p.Accent : p.Button;
        button.ForeColor = primary ? p.AccentForeground : p.Foreground;
        button.FlatAppearance.BorderColor = primary ? p.Accent : p.Border;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(p.Accent, 0.15f) : p.Hover;
        button.FlatAppearance.MouseDownBackColor = primary ? ControlPaint.Dark(p.Accent, 0.05f) : p.Separator;
        button.Padding = new Padding(10, 2, 10, 2);
        button.MinimumSize = new Size(84, 28);
        button.Cursor = Cursors.Hand;
    }

    private const string PrimaryTag = "theme:primary";

    /// <summary>Marks the main action of a dialog (Uložiť); it is drawn in the accent colour.</summary>
    public static void StylePrimary(Button button)
    {
        ArgumentNullException.ThrowIfNull(button);
        button.Tag = PrimaryTag;
        StyleButton(button);
    }

    private static void StyleNumeric(NumericUpDown number)
    {
        ThemePalette p = Current;
        number.BackColor = p.Surface;
        number.ForeColor = p.Foreground;
        number.BorderStyle = BorderStyle.FixedSingle;

        // The arrow buttons are drawn by the system in light colours; paint them over in the theme.
        if (number.Controls.Count > 0 && number.Controls[0] is Control buttons && buttons.Tag as string != HookedTag)
        {
            buttons.Tag = HookedTag;   // hook only once
            buttons.Paint += (_, e) =>
            {
                ThemePalette c = Current;
                Rectangle r = buttons.ClientRectangle;
                using var fill = new SolidBrush(c.Button);
                e.Graphics.FillRectangle(fill, r);
                using var line = new Pen(c.Border);
                int middle = r.Height / 2;
                e.Graphics.DrawLine(line, r.Left, middle, r.Right, middle);
                e.Graphics.DrawLine(line, r.Left, r.Top, r.Left, r.Bottom);
                Color arrow = number.Enabled ? c.Foreground : c.DisabledForeground;
                DrawChevron(e.Graphics, arrow, new Rectangle(r.Left, r.Top, r.Width, middle), up: true);
                DrawChevron(e.Graphics, arrow, new Rectangle(r.Left, middle, r.Width, r.Height - middle), up: false);
            };
        }
    }

    /// <summary>Small arrow (▲ / ▼) centred in <paramref name="bounds"/>.</summary>
    public static void DrawChevron(Graphics g, Color color, Rectangle bounds, bool up)
    {
        ArgumentNullException.ThrowIfNull(g);
        int half = Math.Max(2, Math.Min(bounds.Width, bounds.Height * 2) / 5);
        int cx = bounds.Left + bounds.Width / 2;
        int cy = bounds.Top + bounds.Height / 2;
        int h = Math.Max(2, half / 2);
        Point[] points = up
            ? [new(cx - half, cy + h / 2 + 1), new(cx + half, cy + h / 2 + 1), new(cx, cy - h)]
            : [new(cx - half, cy - h / 2 - 1), new(cx + half, cy - h / 2 - 1), new(cx, cy + h)];
        System.Drawing.Drawing2D.SmoothingMode mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, points);
        g.SmoothingMode = mode;
    }

    /// <summary>Owner-drawn tooltips in the theme's colours.</summary>
    public static ToolTip StyleToolTip(ToolTip toolTip)
    {
        ArgumentNullException.ThrowIfNull(toolTip);
        toolTip.OwnerDraw = true;
        toolTip.BackColor = Current.Surface;
        toolTip.ForeColor = Current.Foreground;
        toolTip.Draw += (_, e) =>
        {
            ThemePalette p = Current;
            using var fill = new SolidBrush(p.Surface);
            e.Graphics.FillRectangle(fill, e.Bounds);
            using var border = new Pen(p.Border);
            e.Graphics.DrawRectangle(border, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            Rectangle text = Rectangle.Inflate(e.Bounds, -4, -2);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, text, p.Foreground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        };
        return toolTip;
    }

    /// <summary>Context menu in the theme (tray menu, widget menu); it follows later theme changes by itself.</summary>
    public static void StyleMenu(ToolStrip menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        void Set()
        {
            menu.Renderer = new ThemedMenuRenderer();
            menu.BackColor = Current.Surface;
            menu.ForeColor = Current.Foreground;
            menu.Font = TextFont;
            menu.Invalidate();
        }

        Set();
        if (Hook(menu, "menu"))
        {
            EventHandler handler = (_, _) => Set();
            Changed += handler;
            menu.Disposed += (_, _) => Changed -= handler;
        }
    }

    /// <summary>
    /// Asks Windows to draw the scroll bars of a list or text box in the theme (dark ones on Windows 10 1809 and newer).
    /// Can be called again after the palette changed.
    /// </summary>
    public static void UseDarkScrollBars(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        void Set() => _ = TrySetWindowTheme(control.Handle, Current.IsDark ? "DarkMode_Explorer" : "Explorer");
        if (control.IsHandleCreated)
        {
            Set();
        }

        if (Hook(control, "scrollbars"))
        {
            control.HandleCreated += (_, _) => Set();
        }
    }

    private static int TrySetWindowTheme(IntPtr handle, string theme)
    {
        try
        {
            return SetWindowTheme(handle, theme, null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return -1;
        }
    }

    /// <summary>
    /// Dark or light title bar (DWMWA_USE_IMMERSIVE_DARK_MODE; attribute 20 on Windows 11 / 10 20H1+, 19 before).
    /// The frame is redrawn at once, so a theme change shows also on a window that is already open.
    /// </summary>
    public static void UseDarkTitleBar(IntPtr handle, bool dark)
    {
        try
        {
            int value = dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, 20, ref value, sizeof(int)) != 0)
            {
                _ = DwmSetWindowAttribute(handle, 19, ref value, sizeof(int));
            }

            _ = SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows: the title bar stays light.
        }
    }

    /// <summary>Text colour readable on <paramref name="background"/> (badges, pills).</summary>
    public static Color ContrastingText(Color background)
    {
        double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255;
        return luminance > 0.6 ? Color.FromArgb(30, 30, 30) : Color.White;
    }

    public static System.Drawing.Drawing2D.GraphicsPath RoundedRectangle(RectangleF r, float radius)
    {
        float d = Math.Max(1f, radius * 2);
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>Menu colours from the palette.</summary>
    private sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
    {
        public ThemedMenuRenderer()
            : base(new MenuColors())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Current.Foreground : Current.DimForeground;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Current.Foreground;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            using var fill = new SolidBrush(Current.Accent);
            e.Graphics.FillRectangle(fill, Rectangle.Inflate(r, 1, 1));
            using var pen = new Pen(Current.AccentForeground, 2f);
            System.Drawing.Drawing2D.SmoothingMode mode = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(pen, new Point[]
            {
                new Point(r.Left + r.Width / 5, r.Top + r.Height / 2),
                new Point(r.Left + r.Width * 2 / 5, r.Top + r.Height * 7 / 10),
                new Point(r.Right - r.Width / 5, r.Top + r.Height * 3 / 10),
            });
            e.Graphics.SmoothingMode = mode;
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public MenuColors()
        {
            UseSystemColors = false;
        }

        public override Color ToolStripDropDownBackground => Current.Surface;
        public override Color ImageMarginGradientBegin => Current.Surface;
        public override Color ImageMarginGradientMiddle => Current.Surface;
        public override Color ImageMarginGradientEnd => Current.Surface;
        public override Color MenuBorder => Current.Border;
        public override Color MenuItemBorder => Current.Hover;
        public override Color MenuItemSelected => Current.Hover;
        public override Color MenuItemSelectedGradientBegin => Current.Hover;
        public override Color MenuItemSelectedGradientEnd => Current.Hover;
        public override Color MenuItemPressedGradientBegin => Current.Hover;
        public override Color MenuItemPressedGradientEnd => Current.Hover;
        public override Color SeparatorDark => Current.Separator;
        public override Color SeparatorLight => Current.Separator;
        public override Color CheckBackground => Current.Accent;
        public override Color CheckSelectedBackground => Current.Accent;
        public override Color CheckPressedBackground => Current.Accent;
    }
}
