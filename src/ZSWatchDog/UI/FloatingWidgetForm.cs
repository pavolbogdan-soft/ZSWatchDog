using System.Drawing.Drawing2D;
using ZSWatchDog.Models;

namespace ZSWatchDog.UI;

/// <summary>
/// Proof of concept of a small always-on-top status widget: Zscaler state, target counts
/// (through tunnel / outside / undetermined) and every watched target (those without a connection dimmed).
/// Hovering a row shows its details, including why the target got its route. When there are more targets
/// than <see cref="MaxVisibleTargetRows"/>, the target list scrolls with the mouse wheel.
/// The widget never takes focus; drag it with the left mouse button, double-click opens the overview
/// (or the history of the target under the cursor), right-click opens the tray menu.
/// The arrow in the top-right corner switches to a compact strip: the Zscaler dot followed by one small
/// coloured badge with the initials of every target (same tooltips), and back. Dropped near the left or right
/// screen edge the strip turns vertical and sticks to that edge; near the top or bottom edge it turns horizontal.
/// </summary>
internal sealed class FloatingWidgetForm : Form
{
    private const int BaseWidth = 320;          // logical pixels at 96 DPI
    private const int BasePadding = 8;
    private const int BaseDot = 10;
    private const int MaxVisibleTargetRows = 12;
    private const int FixedRows = 2;            // Zscaler line and counts line never scroll
    private const int BaseToggle = 16;          // size of the collapse / expand arrow in the list
    private const int CompactPadding = 3;       // compact strip: as thin as possible to sit at a screen edge
    private const int CompactBadge = 18;        // compact strip: diameter of a target badge
    private const int CompactGap = 3;
    private const int CompactToggle = 12;
    private const int DockDistance = 40;        // dropped this close to a screen edge, the strip docks to it
    private const int MaxCompactBadges = 20;    // more badges scroll with the mouse wheel
    private const int ToggleHit = -2;           // hover "row" of the collapse / expand arrow

    // Colours of the global theme (UI/Theme.cs).
    private static Color Background => Theme.Current.Background;
    private static Color Border => Theme.Current.Border;
    private static Color Foreground => Theme.Current.Foreground;
    private static Color DimForeground => Theme.Current.DimForeground;
    private static Color HoverBackground => Theme.Current.Hover;

    private readonly System.ComponentModel.Container components = new();
    private readonly InfoPopupForm _infoPopup;
    private readonly Action<string?> _activateRequested;
    private readonly Action<Point, bool> _moved;
    private readonly Action<bool> _compactChanged;
    private readonly ContextMenuStrip _menu;
    private Font _boldFont;
    private Font _badgeFont;
    private Font _badgeHoverFont;
    private bool _compact;
    private bool _vertical;                 // compact strip runs top to bottom (docked to a side edge)
    private int _compactOffset;             // first badge shown in compact mode
    private List<(Rectangle Bounds, int Row)> _compactHits = [];
    private bool _suppressSnap;
    private List<WidgetRow> _rows = InitialRows();
    private (ZscalerDetectionResult? Status, TargetsSnapshot Snapshot, IReadOnlyDictionary<string, TargetRouteChange> Changes)? _last;
    private int _hoverIndex = -1;           // index into _rows
    private int _scrollOffset;              // first scrollable row shown
    private Point _dragStartCursor;
    private Point _dragStartLocation;
    private bool _mouseDown;
    private bool _dragging;

    /// <summary>One painted line of the widget.</summary>
    /// <param name="Text">Main text.</param>
    /// <param name="Dot">Colour of the dot in front of the text.</param>
    /// <param name="Info">Details shown in the info bubble when hovering the row.</param>
    /// <param name="Target">Target name, when the row belongs to one target.</param>
    /// <param name="Dim">Draw the text in a dimmed colour.</param>
    /// <param name="Counts">
    /// For the summary row: through / outside / undetermined / intercepted counts drawn as coloured dots
    /// (intercepted only when non-zero).
    /// </param>
    private sealed record WidgetRow(
        string Text,
        Color Dot,
        InfoCard Info,
        string? Target,
        bool Dim = false,
        (int Through, int Outside, int Undetermined, int Intercepted)? Counts = null,
        string? RightText = null);

    /// <param name="menu">Context menu shown on right-click (the tray menu).</param>
    /// <param name="activateRequested">Double-click: opens the history of the given target, or the overview when null.</param>
    /// <param name="moved">Called with the new top-left corner and the strip orientation (true = vertical) after a move.</param>
    /// <param name="compact">Start in the compact mode.</param>
    /// <param name="vertical">The compact strip runs vertically.</param>
    /// <param name="compactChanged">Called after the user collapsed (true) or expanded (false) the widget.</param>
    public FloatingWidgetForm(
        ContextMenuStrip menu,
        Action<string?> activateRequested,
        Action<Point, bool> moved,
        bool compact,
        bool vertical,
        Action<bool> compactChanged)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(activateRequested);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(compactChanged);
        _menu = menu;
        _activateRequested = activateRequested;
        _moved = moved;
        _compact = compact;
        _vertical = vertical;
        _compactChanged = compactChanged;

        Text = "ZSWatchDog – widget";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;   // sizes are computed from DeviceDpi in RecalculateSize
        BackColor = Background;
        ForeColor = Foreground;
        Font = new Font(Theme.FontFamilyName, 9F);
        Opacity = 0.92;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

        _boldFont = new Font(Font, FontStyle.Bold);
        _badgeFont = new Font(Font.FontFamily, 6.5F, FontStyle.Bold);
        _badgeHoverFont = new Font(Font.FontFamily, 8F, FontStyle.Bold);
        // Owned by the widget: Windows keeps an owned window above its owner, so the bubble is never covered.
        _infoPopup = new InfoPopupForm { Owner = this };
        Theme.Changed += OnThemeChanged;

        RecalculateSize();
    }

    /// <summary>The widget must not steal focus from the application the user works in.</summary>
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // Topmost via the extended style instead of TopMost, which would activate the window.
            cp.ExStyle |= NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    /// <summary>Places the widget at <paramref name="saved"/> when that is on a screen, otherwise in the bottom-right corner.</summary>
    public void PlaceAt(Point? saved)
    {
        Rectangle bounds = new(saved ?? Point.Empty, Size);
        bool visible = saved is not null && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds)
            && s.WorkingArea.Contains(new Point(bounds.Left + bounds.Width / 2, bounds.Top + 4)));
        if (visible)
        {
            Location = saved!.Value;
            return;
        }

        Rectangle area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
        int margin = Scale(16);
        Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
    }

    /// <summary>Replaces the content with a new check result. Must be called on the UI thread.</summary>
    public void UpdateSnapshot(
        ZscalerDetectionResult? status,
        TargetsSnapshot snapshot,
        IReadOnlyDictionary<string, TargetRouteChange> lastChanges)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(lastChanges);

        _last = (status, snapshot, lastChanges);
        _rows = BuildRows(status, snapshot, lastChanges);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, MaxScrollOffset);
        _compactOffset = Math.Clamp(_compactOffset, 0, MaxCompactOffset);
        RecalculateSize();
        KeepOnTop();
        Invalidate();

        // The rows may have moved; keep the bubble of the item under the cursor current.
        if (_hoverIndex >= 0 && !_dragging)
        {
            RefreshHover();
        }
    }

    /// <summary>The only row before the first check finished.</summary>
    private static List<WidgetRow> InitialRows() =>
        [new("Zisťujem stav…", Theme.Current.StatusUnknown, new InfoCard("Zisťujem stav Zscaleru…", Theme.Current.StatusUnknown, Summary: "Prvá kontrola ešte neskončila."), null, Dim: true)];

    /// <summary>The rows hold palette colours: rebuild them (and recolour the bubble) when the theme changes.</summary>
    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        BackColor = Background;
        ForeColor = Foreground;
        HideTooltip();
        _infoPopup.ApplyTheme();
        if (_last is { } last)
        {
            UpdateSnapshot(last.Status, last.Snapshot, last.Changes);
        }
        else
        {
            _rows = InitialRows();
            Invalidate();
        }
    }

    private static List<WidgetRow> BuildRows(
        ZscalerDetectionResult? status,
        TargetsSnapshot snapshot,
        IReadOnlyDictionary<string, TargetRouteChange> lastChanges)
    {
        var rows = new List<WidgetRow>();
        string time = snapshot.TakenAt == DateTime.MinValue ? "–" : snapshot.TakenAt.ToString("HH:mm:ss");

        // 1) Zscaler state.
        var headerFields = new List<KeyValuePair<string, string>>();
        if (status is not null)
        {
            headerFields.Add(new("Technicky", status.Description));
        }

        if (status is { Reasons.Count: > 0 })
        {
            headerFields.Add(new("Indikátory", string.Join(", ", status.Reasons)));
        }

        headerFields.Add(new("Virtuálny adaptér", snapshot.ZscalerAdapter ?? "nenájdený"));
        headerFields.Add(new("Aktualizované", time));
        rows.Add(new WidgetRow(
            StatusTitle(status?.Status),
            StatusColor(status?.Status),
            new InfoCard(
                StatusTitle(status?.Status),
                StatusColor(status?.Status),
                Badge: status?.Status.ToShortText(),
                Summary: StatusExplanation(status?.Status),
                Fields: headerFields,
                Hint: "Ťahaním presuniete · dvojklik otvorí prehľad · pravé tlačidlo otvorí menu · koliesko myši posúva ciele"),
            Target: null));

        // 2) Counts.
        if (snapshot.Targets.Count == 0)
        {
            rows.Add(new WidgetRow("Žiadne sledované ciele", Theme.Current.StatusUnknown,
                new InfoCard("Žiadne sledované ciele", Theme.Current.StatusUnknown,
                    Summary: "Ciele pridáte v Nastaveniach (pravé tlačidlo → Nastavenia a zoznam domén...)."),
                null, Dim: true));
            return rows;
        }

        int through = snapshot.Count(TargetRoute.ThroughTunnel);
        int outside = snapshot.Count(TargetRoute.OutsideTunnel);
        int undetermined = snapshot.Count(TargetRoute.Undetermined);
        int intercepted = snapshot.Count(TargetRoute.Intercepted);
        rows.Add(new WidgetRow(
            string.Empty,
            Color.Empty,
            new InfoCard(
                $"Ciele v zozname: {snapshot.Targets.Count}",
                Theme.Current.StatusUnknown,
                Summary: $"Aktívne spojenie má {snapshot.Targets.Count(t => t.ConnectionCount > 0)} z nich.",
                Fields:
                [
                    new($"{RouteLabel(TargetRoute.ThroughTunnel)}: {through}", RouteExplanation(TargetRoute.ThroughTunnel)),
                    new($"{RouteLabel(TargetRoute.Intercepted)}: {intercepted}", RouteExplanation(TargetRoute.Intercepted)),
                    new($"{RouteLabel(TargetRoute.OutsideTunnel)}: {outside}", RouteExplanation(TargetRoute.OutsideTunnel)),
                    new($"{RouteLabel(TargetRoute.Undetermined)}: {undetermined}", RouteExplanation(TargetRoute.Undetermined)),
                ]),
            Target: null,
            Counts: (through, outside, undetermined, intercepted)));

        // 3) All targets: connected ones first, the risky routes first within each group.
        foreach (TargetObservation target in snapshot.Targets
                     .OrderByDescending(t => t.ConnectionCount > 0)
                     .ThenBy(t => RouteOrder(t.Route))
                     .ThenBy(t => t.Target, StringComparer.OrdinalIgnoreCase))
        {
            bool connected = target.ConnectionCount > 0;
            rows.Add(new WidgetRow(
                target.Target,
                RouteColor(target.Route),
                DescribeTarget(target, lastChanges),
                target.Target,
                Dim: !connected,
                RightText: connected
                    ? $"{RouteLabel(target.Route)} · {target.ConnectionCount}"
                    : RouteLabel(target.Route)));
        }

        return rows;
    }

    private static InfoCard DescribeTarget(TargetObservation target, IReadOnlyDictionary<string, TargetRouteChange> lastChanges)
    {
        var fields = new List<KeyValuePair<string, string>>
        {
            new("Spojenia", target.ConnectionCount > 0
                ? target.ConnectionCount.ToString()
                : "žiadne (stav podľa DNS a smerovacej tabuľky)"),
        };
        if (target.Adapters.Count > 0)
        {
            fields.Add(new("Adaptér", string.Join(", ", target.Adapters)));
        }

        if (target.Addresses.Count > 0)
        {
            fields.Add(new("IP adresy", string.Join(", ", target.Addresses)));
        }

        if (lastChanges.TryGetValue(target.Target, out TargetRouteChange? change))
        {
            fields.Add(new("Posledná zmena", $"{change.At:HH:mm:ss}  {change.Transition}"));
        }

        return new InfoCard(
            target.Target,
            RouteColor(target.Route),
            Badge: target.ConnectionCount > 0
                ? $"{RouteLabel(target.Route)} · {target.ConnectionCount}"
                : RouteLabel(target.Route),
            Summary: Capitalize(RouteExplanation(target.Route)) + ".",
            Fields: fields,
            SectionTitle: "Dôvod zaradenia",
            SectionText: string.IsNullOrWhiteSpace(target.Note) ? null : target.Note,
            Hint: "Dvojklik otvorí históriu detekcií tohto cieľa.");
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>
    /// Two letters for a compact badge: the first two letters of a single name (<c>youtube.com</c> → "Yo"),
    /// or the initials of the first and the main label (<c>chat.google.com</c> → "CG"). "IP" for addresses.
    /// </summary>
    internal static string Initials(string target)
    {
        if (System.Net.IPAddress.TryParse(target, out _))
        {
            return "IP";
        }

        List<string> labels = target.Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (labels.Count > 1)
        {
            labels.RemoveAt(labels.Count - 1);     // top-level domain
        }

        labels.RemoveAll(l => l.Equals("www", StringComparison.OrdinalIgnoreCase));
        if (labels.Count == 0)
        {
            return "?";
        }

        if (labels.Count == 1)
        {
            string name = labels[0];
            return name.Length == 1
                ? name.ToUpperInvariant()
                : char.ToUpperInvariant(name[0]) + name.Substring(1, 1).ToLowerInvariant();
        }

        return $"{char.ToUpperInvariant(labels[0][0])}{char.ToUpperInvariant(labels[^1][0])}";
    }

    /// <summary>Headline of the widget: what the Zscaler state means for the user, not the traffic-light colour.</summary>
    internal static string StatusTitle(ZscalerStatus? status) => status switch
    {
        ZscalerStatus.Red => "Zscaler sleduje prevádzku",
        ZscalerStatus.Yellow => "Zscaler čiastočne zapnutý",
        ZscalerStatus.Green => "Zscaler vypnutý, nič nesleduje",
        _ => "Zisťujem stav Zscaleru…",
    };

    internal static string StatusExplanation(ZscalerStatus? status) => status switch
    {
        ZscalerStatus.Red =>
            "Zscaler beží a prevádzka tohto počítača ide cez jeho tunel." + Environment.NewLine +
            "Správca Zscaleru ju môže vidieť a filtrovať (okrem výnimiek, ktoré idú priamo).",
        ZscalerStatus.Yellow =>
            "Zscaler nemá aktívny tunel, ale bežia jeho procesy alebo je nastavený proxy / PAC." + Environment.NewLine +
            "Časť prevádzky môže ísť cez Zscaler.",
        ZscalerStatus.Green => "Zscaler nebeží, prevádzka ide priamo do internetu.",
        _ => "Prvá kontrola ešte neskončila.",
    };

    /// <summary>Short user-facing name of a route: does Zscaler see the traffic to the target?</summary>
    private static string RouteLabel(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => "sledované",
        TargetRoute.OutsideTunnel => "nesledované",
        TargetRoute.Intercepted => "zachytené",
        _ => "neurčené",
    };

    private static string RouteExplanation(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => "ide cez Zscaler tunel, Zscaler ho vidí",
        TargetRoute.OutsideTunnel => "ide priamo, mimo Zscaleru",
        TargetRoute.Intercepted => "Zscaler spojenie na PC zachytil (vidí ho); či ide do firemného cloudu, sa zistiť nedá",
        _ => "nedá sa zistiť, či ide cez Zscaler",
    };

    private static int RouteOrder(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => 0,
        TargetRoute.Intercepted => 1,
        TargetRoute.Undetermined => 2,
        _ => 3,
    };

    private static Color StatusColor(ZscalerStatus? status) => Theme.Current.StatusColor(status);

    /// <summary>Same meaning as the tray icon: red = Zscaler sees the traffic, green = it bypasses Zscaler.</summary>
    private static Color RouteColor(TargetRoute route) => Theme.Current.RouteColor(route);

    private int Scale(int logical) => (int)Math.Round(logical * DeviceDpi / 96.0);

    private int RowHeight => Math.Max(Font.Height, _boldFont.Height) + Scale(6);

    private int FixedCount => Math.Min(FixedRows, _rows.Count);

    private int ScrollableCount => _rows.Count - FixedCount;

    private int VisibleCount => FixedCount + Math.Min(ScrollableCount, MaxVisibleTargetRows);

    private int MaxScrollOffset => Math.Max(0, ScrollableCount - MaxVisibleTargetRows);

    /// <summary>Index into <see cref="_rows"/> of the row painted in the given visible slot.</summary>
    private int RowForSlot(int slot) => slot < FixedCount ? slot : slot + _scrollOffset;

    private int MaxCompactOffset => Math.Max(0, ScrollableCount - MaxCompactBadges);

    /// <summary>The collapse / expand arrow: top-right in the list and the horizontal strip, at the bottom of the vertical strip.</summary>
    private Rectangle ToggleBounds
    {
        get
        {
            if (!_compact)
            {
                int padding = Scale(BasePadding);
                int size = Scale(BaseToggle);
                return new Rectangle(ClientSize.Width - padding - size, padding + (RowHeight - size) / 2, size, size);
            }

            int pad = Scale(CompactPadding);
            int toggle = Scale(CompactToggle);
            int offset = (Scale(CompactBadge) - toggle) / 2;
            return _vertical
                ? new Rectangle(pad + offset, ClientSize.Height - pad - toggle, toggle, toggle)
                : new Rectangle(ClientSize.Width - pad - toggle, pad + offset, toggle, toggle);
        }
    }

    private void RecalculateSize()
    {
        int padding = Scale(BasePadding);
        Size size;
        if (_compact)
        {
            int pad = Scale(CompactPadding);
            int badge = Scale(CompactBadge);
            int gap = Scale(CompactGap);
            var hits = new List<(Rectangle Bounds, int Row)>();
            int along = pad;   // position along the strip

            Rectangle Slot(int position) => _vertical
                ? new Rectangle(pad, position, badge, badge)
                : new Rectangle(position, pad, badge, badge);

            if (_rows.Count > 0)
            {
                hits.Add((Slot(along), 0));   // Zscaler state
                along += badge + Scale(7);    // room for the separator
            }

            int shown = Math.Min(ScrollableCount, MaxCompactBadges);
            for (int b = 0; b < shown; b++)
            {
                hits.Add((Slot(along), FixedCount + _compactOffset + b));
                along += badge + gap;
            }

            _compactHits = hits;
            int length = along + Scale(2) + Scale(CompactToggle) + pad;
            int thickness = pad * 2 + badge;
            size = _vertical ? new Size(thickness, length) : new Size(length, thickness);
        }
        else
        {
            size = new Size(Scale(BaseWidth), padding * 2 + VisibleCount * RowHeight);
        }

        if (ClientSize != size)
        {
            ClientSize = size;
            if (Visible && !_suppressSnap)
            {
                SnapIntoWorkingArea(Screen.FromRectangle(Bounds));
            }
        }
    }

    private int RowAt(Point client)
    {
        if (ToggleBounds.Contains(client))
        {
            return ToggleHit;
        }

        if (_compact)
        {
            foreach ((Rectangle bounds, int row) in _compactHits)
            {
                if (bounds.Contains(client) && row < _rows.Count)
                {
                    return row;
                }
            }

            return -1;
        }

        int y = client.Y - Scale(BasePadding);
        if (y < 0)
        {
            return -1;
        }

        int slot = y / RowHeight;
        return slot < VisibleCount ? RowForSlot(slot) : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawToggle(g);

        if (_compact)
        {
            PaintCompact(g);
            return;
        }

        int padding = Scale(BasePadding);
        int dot = Scale(BaseDot);
        int rowHeight = RowHeight;
        int width = ClientSize.Width - 2 * padding;

        int visible = VisibleCount;
        for (int slot = 0; slot < visible; slot++)
        {
            int i = RowForSlot(slot);
            WidgetRow row = _rows[i];
            var bounds = new Rectangle(padding, padding + slot * rowHeight, width - (MaxScrollOffset > 0 ? Scale(6) : 0), rowHeight);

            if (i == _hoverIndex)
            {
                using var hover = new SolidBrush(HoverBackground);
                g.FillRectangle(hover, Rectangle.Inflate(bounds, Scale(4), 0));
            }

            if (row.Counts is { } counts)
            {
                DrawCounts(g, bounds, counts, dot);
                continue;
            }

            DrawDot(g, row.Dot, bounds.Left, bounds.Top + (rowHeight - dot) / 2, dot);

            Font font = i == 0 ? _boldFont : Font;
            int textLeft = bounds.Left + dot + Scale(6);
            int rightWidth = i == 0 ? Scale(BaseToggle) + Scale(4) : 0;
            if (row.RightText is { } right)
            {
                Size measured = TextRenderer.MeasureText(g, right, Font);
                rightWidth = measured.Width;
                TextRenderer.DrawText(g, right, Font,
                    new Rectangle(bounds.Right - rightWidth, bounds.Top, rightWidth, rowHeight),
                    DimForeground, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            }

            TextRenderer.DrawText(g, row.Text, font,
                new Rectangle(textLeft, bounds.Top, bounds.Right - rightWidth - Scale(4) - textLeft, rowHeight),
                row.Dim ? DimForeground : Foreground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            // Separator under the Zscaler line.
            if (i == 0 && _rows.Count > 1)
            {
                using var pen = new Pen(Border);
                g.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
            }
        }

        // Scroll bar of the target list.
        if (MaxScrollOffset > 0)
        {
            int trackTop = padding + FixedCount * rowHeight + Scale(2);
            int trackHeight = (visible - FixedCount) * rowHeight - Scale(4);
            int thumbHeight = Math.Max(Scale(12), trackHeight * MaxVisibleTargetRows / ScrollableCount);
            int thumbTop = trackTop + (trackHeight - thumbHeight) * _scrollOffset / MaxScrollOffset;
            using var thumb = new SolidBrush(Border);
            g.FillRectangle(thumb, ClientSize.Width - padding - Scale(3), thumbTop, Scale(3), thumbHeight);
        }

        using var borderPen = new Pen(Border);
        g.SmoothingMode = SmoothingMode.None;
        g.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void PaintCompact(Graphics g)
    {
        (Rectangle Bounds, int Index)? zoomed = null;
        foreach ((Rectangle bounds, int index) in _compactHits)
        {
            if (index >= _rows.Count)
            {
                continue;
            }

            if (index == 0)
            {
                using var separator = new Pen(Border);
                if (_vertical)
                {
                    int y = bounds.Bottom + Scale(3);
                    g.DrawLine(separator, bounds.Left + Scale(2), y, bounds.Right - Scale(2), y);
                }
                else
                {
                    int x = bounds.Right + Scale(3);
                    g.DrawLine(separator, x, bounds.Top + Scale(2), x, bounds.Bottom - Scale(2));
                }
            }

            if (index == _hoverIndex)
            {
                zoomed = (bounds, index);   // drawn last, so it lies over its neighbours
                continue;
            }

            DrawCompactItem(g, _rows[index], index, bounds, _badgeFont, zoomed: false);
        }

        // Hover "zoom": the item under the cursor grows to the full strip thickness and gets a light ring,
        // so it is clear which target the tooltip describes.
        if (zoomed is { } hover)
        {
            int grow = Scale(CompactPadding);
            Rectangle big = Rectangle.Inflate(hover.Bounds, grow, grow);
            using (var background = new SolidBrush(Background))
            {
                g.FillEllipse(background, big);
            }

            DrawCompactItem(g, _rows[hover.Index], hover.Index, big, _badgeHoverFont, zoomed: true);
        }

        // Thin bar along the badges when they scroll (under them, or right of them in the vertical strip).
        if (MaxCompactOffset > 0 && _compactHits.Count > 1)
        {
            Rectangle first = _compactHits[1].Bounds;
            Rectangle last = _compactHits[^1].Bounds;
            int track = _vertical ? last.Bottom - first.Top : last.Right - first.Left;
            int thumbLength = Math.Max(Scale(12), track * MaxCompactBadges / ScrollableCount);
            int thumbStart = (track - thumbLength) * _compactOffset / MaxCompactOffset;
            using var thumb = new SolidBrush(Border);
            if (_vertical)
            {
                g.FillRectangle(thumb, ClientSize.Width - Scale(2), first.Top + thumbStart, Scale(1) + 1, thumbLength);
            }
            else
            {
                g.FillRectangle(thumb, first.Left + thumbStart, ClientSize.Height - Scale(2), thumbLength, Scale(1) + 1);
            }
        }

        using var borderPen = new Pen(Border);
        g.SmoothingMode = SmoothingMode.None;
        g.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    /// <summary>Draws the Zscaler dot (index 0) or a target badge into <paramref name="bounds"/>.</summary>
    private void DrawCompactItem(Graphics g, WidgetRow row, int index, Rectangle bounds, Font font, bool zoomed)
    {
        if (index == 0)
        {
            // Zscaler state: a plain dot, a bit smaller than the badges.
            int inset = Scale(zoomed ? 3 : 4);
            DrawDot(g, row.Dot, bounds.Left + inset, bounds.Top + inset, bounds.Width - 2 * inset);
        }
        else
        {
            // Target badge: route colour, faded when there is no active connection.
            Color fill = row.Dim ? Color.FromArgb(zoomed ? 110 : 70, row.Dot) : row.Dot;
            using (var brush = new SolidBrush(fill))
            {
                g.FillEllipse(brush, bounds);
            }

            if (row.Dim)
            {
                using var ring = new Pen(Color.FromArgb(160, row.Dot), Math.Max(1, Scale(1)));
                g.DrawEllipse(ring, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
            }

            TextRenderer.DrawText(g, row.Target is { } target ? Initials(target) : "?", font, bounds,
                row.Dim ? Foreground : Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        if (zoomed)
        {
            using var highlight = new Pen(Color.White, Math.Max(1, Scale(1)));
            g.DrawEllipse(highlight, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
        }
    }

    /// <summary>Arrow in the top-right corner: up = collapse to the strip, down = expand to the list.</summary>
    private void DrawToggle(Graphics g)
    {
        Rectangle bounds = ToggleBounds;
        if (_hoverIndex == ToggleHit)
        {
            using var hover = new SolidBrush(HoverBackground);
            g.FillRectangle(hover, Rectangle.Inflate(bounds, Scale(2), Scale(2)));
        }

        int inset = Scale(_compact ? 2 : 4);
        Rectangle r = Rectangle.Inflate(bounds, -inset, -inset);
        PointF[] arrow = _compact
            ? [new(r.Left, r.Top + r.Height * 0.25f), new(r.Right, r.Top + r.Height * 0.25f), new(r.Left + r.Width / 2f, r.Bottom - r.Height * 0.15f)]
            : [new(r.Left, r.Bottom - r.Height * 0.25f), new(r.Right, r.Bottom - r.Height * 0.25f), new(r.Left + r.Width / 2f, r.Top + r.Height * 0.15f)];
        using var brush = new SolidBrush(_hoverIndex == ToggleHit ? Foreground : DimForeground);
        g.FillPolygon(brush, arrow);
    }

    private void SetCompact(bool compact)
    {
        if (_compact == compact)
        {
            return;
        }

        _compact = compact;
        _hoverIndex = -1;
        HideTooltip();
        RecalculateSize();
        if (compact)
        {
            // Back to the strip: stick to the nearest edge again (the list may have been pushed away from it).
            DockToEdge(Screen.FromRectangle(Bounds));
            _moved(Location, _vertical);
        }

        Invalidate();
        _compactChanged(compact);
    }

    private void DrawCounts(
        Graphics g, Rectangle bounds, (int Through, int Outside, int Undetermined, int Intercepted) counts, int dot)
    {
        // "Intercepted" only occurs in the Zscaler driver mode, so it takes room only when something is in it.
        var parts = new List<(int Count, Color Color, string Label)>
        {
            (counts.Through, RouteColor(TargetRoute.ThroughTunnel), RouteLabel(TargetRoute.ThroughTunnel)),
        };
        if (counts.Intercepted > 0)
        {
            parts.Add((counts.Intercepted, RouteColor(TargetRoute.Intercepted), RouteLabel(TargetRoute.Intercepted)));
        }

        parts.Add((counts.Outside, RouteColor(TargetRoute.OutsideTunnel), RouteLabel(TargetRoute.OutsideTunnel)));
        parts.Add((counts.Undetermined, RouteColor(TargetRoute.Undetermined), RouteLabel(TargetRoute.Undetermined)));

        // Laid out one after another (the labels differ in length), starting at the left edge.
        int left = bounds.Left;
        int gap = Scale(12);
        foreach ((int count, Color color, string label) in parts)
        {
            string text = $"{count} {label}";
            int textWidth = TextRenderer.MeasureText(g, text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            DrawDot(g, color, left, bounds.Top + (bounds.Height - dot) / 2, dot);
            int textLeft = left + dot + Scale(4);
            TextRenderer.DrawText(g, text, Font,
                new Rectangle(textLeft, bounds.Top, Math.Max(0, bounds.Right - textLeft), bounds.Height),
                count > 0 ? Foreground : DimForeground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            left = textLeft + textWidth + gap;
        }
    }

    private static void DrawDot(Graphics g, Color color, int x, int y, int size)
    {
        if (color.IsEmpty)
        {
            return;
        }

        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x, y, size, size);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _mouseDown = true;
            _dragging = false;
            _dragStartCursor = Cursor.Position;
            _dragStartLocation = Location;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_mouseDown)
        {
            Point cursor = Cursor.Position;
            Size drag = SystemInformation.DragSize;
            if (!_dragging && (Math.Abs(cursor.X - _dragStartCursor.X) > drag.Width || Math.Abs(cursor.Y - _dragStartCursor.Y) > drag.Height))
            {
                _dragging = true;
                HideTooltip();
            }

            if (_dragging)
            {
                Location = new Point(
                    _dragStartLocation.X + cursor.X - _dragStartCursor.X,
                    _dragStartLocation.Y + cursor.Y - _dragStartCursor.Y);
                return;
            }
        }

        int index = RowAt(e.Location);
        if (index != _hoverIndex)
        {
            SetHover(index);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_compact)
        {
            int badgeOffset = Math.Clamp(_compactOffset - Math.Sign(e.Delta) * SystemInformation.MouseWheelScrollLines, 0, MaxCompactOffset);
            if (badgeOffset != _compactOffset)
            {
                _compactOffset = badgeOffset;
                RecalculateSize();
                Invalidate();
                RefreshHover();
            }

            return;
        }

        int offset = Math.Clamp(_scrollOffset - Math.Sign(e.Delta) * SystemInformation.MouseWheelScrollLines, 0, MaxScrollOffset);
        if (offset == _scrollOffset)
        {
            return;
        }

        _scrollOffset = offset;
        Invalidate();
        RefreshHover();
    }

    /// <summary>Re-evaluates which row is under the cursor (after scrolling or new data).</summary>
    private void RefreshHover()
    {
        Point client = PointToClient(Cursor.Position);
        int index = ClientRectangle.Contains(client) ? RowAt(client) : -1;
        if (index != _hoverIndex)
        {
            SetHover(index);
        }
        else if (index >= 0 || index == ToggleHit)
        {
            ShowInfo(index);   // same item, maybe new content or position
        }
    }

    private void SetHover(int index)
    {
        _hoverIndex = index;
        Invalidate();
        if (index >= 0 || index == ToggleHit)
        {
            ShowInfo(index);
        }
        else
        {
            HideTooltip();
        }
    }

    private InfoCard ToggleInfo => new(
        _compact ? "Rozbaliť na zoznam cieľov" : "Zbaliť na kompaktný pás",
        Theme.Current.StatusUnknown,
        Summary: _compact
            ? "Zobrazí ciele ako zoznam s názvami a stavom."
            : "Ciele sa zobrazia ako krúžky s iniciálami. Pri ľavom alebo pravom okraji obrazovky sa pás otočí na výšku.");

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && _mouseDown)
        {
            _mouseDown = false;
            Capture = false;
            if (_dragging)
            {
                _dragging = false;
                DockToEdge(Screen.FromPoint(Cursor.Position));
                _moved(Location, _vertical);
            }
            else if (ToggleBounds.Contains(e.Location))
            {
                SetCompact(!_compact);
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            HideTooltip();
            _menu.Show(this, e.Location);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int index = RowAt(e.Location);
        if (index == ToggleHit)
        {
            return;   // each click already toggled
        }

        HideTooltip();
        _activateRequested(index >= 0 ? _rows[index].Target : null);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragging)
        {
            return;
        }

        _hoverIndex = -1;
        HideTooltip();
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (_boldFont is not null)   // null while the constructor sets the first font
        {
            Font old = _boldFont;
            _boldFont = new Font(Font, FontStyle.Bold);
            old.Dispose();
            Font oldBadge = _badgeFont;
            _badgeFont = new Font(Font.FontFamily, 6.5F, FontStyle.Bold);
            oldBadge.Dispose();
            Font oldHover = _badgeHoverFont;
            _badgeHoverFont = new Font(Font.FontFamily, 8F, FontStyle.Bold);
            oldHover.Dispose();
            RecalculateSize();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        RecalculateSize();
        Invalidate();
    }

    /// <summary>
    /// After a drop: the compact strip near a left / right edge turns vertical and sticks to that edge,
    /// near a top / bottom edge it turns horizontal and sticks to it (the closer edge wins in a corner).
    /// Then the widget is moved fully onto the screen.
    /// </summary>
    private void DockToEdge(Screen screen)
    {
        Rectangle area = screen.WorkingArea;
        if (_compact)
        {
            int left = Left - area.Left;
            int right = area.Right - Right;
            int top = Top - area.Top;
            int bottom = area.Bottom - Bottom;
            int side = Math.Min(left, right);
            int topOrBottom = Math.Min(top, bottom);
            int threshold = Scale(DockDistance);

            bool? vertical = null;
            if (side <= threshold && (topOrBottom > threshold || side < topOrBottom))
            {
                vertical = true;
            }
            else if (topOrBottom <= threshold)
            {
                vertical = false;
            }

            if (vertical is { } turn)
            {
                if (turn != _vertical)
                {
                    _vertical = turn;
                    _compactHits = [];
                    _hoverIndex = -1;
                    HideTooltip();
                    Point anchor = Location;
                    RecalculateSizeWithoutSnap();
                    Location = anchor;
                }

                if (turn)
                {
                    Left = right < left ? area.Right - Width : area.Left;
                }
                else
                {
                    Top = bottom < top ? area.Bottom - Height : area.Top;
                }
            }
        }

        SnapIntoWorkingArea(screen);
        Invalidate();
    }

    private void RecalculateSizeWithoutSnap()
    {
        _suppressSnap = true;
        try
        {
            RecalculateSize();
        }
        finally
        {
            _suppressSnap = false;
        }
    }

    /// <summary>Moves the widget fully onto the given screen (where it was dropped, or where it is when it grows).</summary>
    private void SnapIntoWorkingArea(Screen screen)
    {
        Rectangle area = screen.WorkingArea;
        Location = new Point(
            Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    }

    /// <summary>Other topmost windows (e.g. the taskbar) can cover the widget; put it back on top without activating it.</summary>
    private void KeepOnTop()
    {
        if (IsHandleCreated && Visible)
        {
            NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            _infoPopup.BringAboveOwner();
        }
    }

    /// <summary>Shows the info bubble of an item (row, badge or the toggle arrow) at the widget's edge.</summary>
    private void ShowInfo(int index)
    {
        if (_dragging || !Visible)
        {
            return;
        }

        InfoCard card;
        Rectangle anchor;
        if (index == ToggleHit)
        {
            card = ToggleInfo;
            anchor = ToggleBounds;
        }
        else if (index >= 0 && index < _rows.Count && ItemBounds(index) is { } bounds)
        {
            card = _rows[index].Info;
            anchor = bounds;
        }
        else
        {
            HideTooltip();
            return;
        }

        // The horizontal strip opens the bubble above or below itself, the list and the vertical strip beside.
        bool beside = !_compact || _vertical;
        _infoPopup.ShowCard(card, RectangleToScreen(anchor), Bounds, beside);
    }

    /// <summary>Client rectangle of a row (list) or a badge (compact strip), or null when it is scrolled away.</summary>
    private Rectangle? ItemBounds(int index)
    {
        if (_compact)
        {
            foreach ((Rectangle bounds, int row) in _compactHits)
            {
                if (row == index)
                {
                    return bounds;
                }
            }

            return null;
        }

        int slot = index < FixedCount ? index : index - _scrollOffset;
        if (slot < 0 || slot >= VisibleCount || (index >= FixedCount && slot < FixedCount))
        {
            return null;
        }

        int padding = Scale(BasePadding);
        return new Rectangle(padding, padding + slot * RowHeight, ClientSize.Width - 2 * padding, RowHeight);
    }

    private void HideTooltip() => _infoPopup.HideCard();

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (_dragging)
        {
            HideTooltip();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Changed -= OnThemeChanged;
            components.Dispose();
            _infoPopup.Dispose();
            _boldFont.Dispose();
            _badgeFont.Dispose();
            _badgeHoverFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
