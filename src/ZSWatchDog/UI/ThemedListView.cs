using System.Runtime.CompilerServices;

namespace ZSWatchDog.UI;

/// <summary>
/// Owner-drawn details list in the app's theme: dim column headers, taller rows with alternating background,
/// the row's state as a coloured stripe on the left (and coloured text in <see cref="AccentColumn"/>),
/// and optional section rows (<see cref="AddSection"/>) that replace ListView groups, which cannot be themed.
/// </summary>
internal sealed class ThemedListView : ListView
{
    private const TextFormatFlags CellFlags =
        TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    private readonly ConditionalWeakTable<ListViewItem, RowAccent> _accents = new();
    private ImageList? _rowHeightImages;
    private int _lastColumnMinWidth = -1;
    private bool _fitting;

    public ThemedListView()
    {
        OwnerDraw = true;
        DoubleBuffered = true;
        View = View.Details;
        FullRowSelect = true;
        GridLines = false;
        HeaderStyle = ColumnHeaderStyle.Nonclickable;
        BorderStyle = BorderStyle.None;
        ApplyTheme();
    }

    /// <summary>Column whose text is drawn in the row's accent colour (e.g. the route); -1 for none.</summary>
    public int AccentColumn { get; set; } = -1;

    /// <summary>The last column grows to the list's width, so no unthemed header area is left on the right.</summary>
    public bool FillLastColumn { get; set; } = true;

    /// <summary>Re-reads colours and fonts from <see cref="Theme.Current"/>.</summary>
    public void ApplyTheme()
    {
        BackColor = Theme.Current.Surface;
        ForeColor = Theme.Current.Foreground;
        Font = Theme.TextFont;
        Theme.UseDarkScrollBars(this);
        Invalidate();
    }

    /// <summary>
    /// Colour of the stripe on the left of <paramref name="item"/> and of the text in <paramref name="column"/>
    /// (default <see cref="AccentColumn"/>).
    /// </summary>
    public void SetAccent(ListViewItem item, Color color, int? column = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        _accents.AddOrUpdate(item, new RowAccent(color, column ?? AccentColumn));
    }

    /// <summary>Adds a heading row (like a ListView group header): a coloured dot and UPPERCASE dim text.</summary>
    public ListViewItem AddSection(string text, Color accent)
    {
        var item = new ListViewItem(text) { Tag = new ListSection(text, accent) };
        Items.Add(item);
        return item;
    }

    /// <summary>Whether <paramref name="item"/> is a section heading added by <see cref="AddSection"/>.</summary>
    public static bool IsSection(ListViewItem? item) => item?.Tag is ListSection;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateRowHeight();
        FitLastColumn();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateRowHeight();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitLastColumn();
    }

    protected override void OnColumnWidthChanged(ColumnWidthChangedEventArgs e)
    {
        base.OnColumnWidthChanged(e);
        if (!_fitting && e.ColumnIndex < Columns.Count - 1)
        {
            FitLastColumn();
        }
    }

    protected override void OnItemSelectionChanged(ListViewItemSelectionChangedEventArgs e)
    {
        if (e.IsSelected && e.Item is { } item && IsSection(item))
        {
            item.Selected = false;   // headings are not selectable
            return;
        }

        base.OnItemSelectionChanged(e);
    }

    protected override void OnItemActivate(EventArgs e)
    {
        if (!IsSection(FocusedItem))
        {
            base.OnItemActivate(e);
        }
    }

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        ThemePalette p = Theme.Current;
        Graphics g = e.Graphics;
        using (var fill = new SolidBrush(p.SurfaceAlt))
        {
            g.FillRectangle(fill, e.Bounds);
        }

        using (var line = new Pen(p.Border))
        {
            g.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        if (e.ColumnIndex < Columns.Count - 1)
        {
            using var separator = new Pen(p.Separator);
            g.DrawLine(separator, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);
        }

        int padding = Scale(8);
        Rectangle text = new(e.Bounds.X + padding, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 2 * padding), e.Bounds.Height);
        TextRenderer.DrawText(g, e.Header?.Text, Theme.SmallFont, text, p.DimForeground, CellFlags | Align(e.Header?.TextAlign));
    }

    /// <summary>The whole row is drawn here (also on hover, when Windows sends no sub-item events).</summary>
    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        e.DrawDefault = false;
        ThemePalette p = Theme.Current;
        Graphics g = e.Graphics;
        ListViewItem item = e.Item;
        Rectangle row = new(0, e.Bounds.Y, Math.Max(e.Bounds.Right, ClientSize.Width), e.Bounds.Height);

        if (item.Tag is ListSection section)
        {
            DrawSection(g, row, section);
            return;
        }

        Color background = item.Selected
            ? p.Selection
            : e.ItemIndex % 2 == 1 ? p.SurfaceAlt : p.Surface;
        using (var fill = new SolidBrush(background))
        {
            g.FillRectangle(fill, row);
        }

        RowAccent? accent = _accents.TryGetValue(item, out RowAccent? found) ? found : null;
        int stripe = Scale(3);
        if (accent is not null)
        {
            using var brush = new SolidBrush(accent.Color);
            g.FillRectangle(brush, e.Bounds.X, row.Y, stripe, row.Height);
        }

        int padding = Scale(8);
        int x = e.Bounds.X;
        for (int i = 0; i < Columns.Count; i++)
        {
            int width = Columns[i].Width;
            string text = i < item.SubItems.Count ? item.SubItems[i].Text : string.Empty;
            Color color = accent is not null && i == accent.Column && !item.Selected ? accent.Color : item.ForeColor;
            if (color.IsEmpty || color == SystemColors.WindowText)
            {
                color = p.Foreground;
            }

            int left = x + padding + (i == 0 ? stripe : 0);
            var cell = new Rectangle(left, row.Y, Math.Max(0, x + width - padding / 2 - left), row.Height);
            TextRenderer.DrawText(g, text, Font, cell, color, CellFlags | Align(Columns[i].TextAlign));
            x += width;
        }

        if (item.Focused && item.Selected && Focused)
        {
            using var pen = new Pen(p.Accent);
            g.DrawRectangle(pen, row.X, row.Y, row.Width - 1, row.Height - 1);
        }
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        e.DrawDefault = false;   // already drawn in OnDrawItem
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rowHeightImages?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void DrawSection(Graphics g, Rectangle row, ListSection section)
    {
        ThemePalette p = Theme.Current;
        using (var fill = new SolidBrush(p.Background))
        {
            g.FillRectangle(fill, row);
        }

        int padding = Scale(8);
        int dot = Scale(8);
        int dotY = row.Y + (row.Height - dot) / 2 + Scale(2);
        System.Drawing.Drawing2D.SmoothingMode mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(section.Accent))
        {
            g.FillEllipse(brush, row.X + padding, dotY, dot, dot);
        }

        g.SmoothingMode = mode;
        int textLeft = row.X + padding + dot + Scale(6);
        var text = new Rectangle(textLeft, row.Y + Scale(3), Math.Max(0, row.Right - textLeft - padding), row.Height - Scale(3));
        TextRenderer.DrawText(g, section.Text.ToUpperInvariant(), Theme.SectionFont, text, p.DimForeground, CellFlags);
        using var line = new Pen(p.Separator);
        g.DrawLine(line, row.X, row.Bottom - 1, row.Right, row.Bottom - 1);
    }

    /// <summary>Row height comes from the small image list (the only way to make ListView rows taller).</summary>
    private void UpdateRowHeight()
    {
        int height = Math.Max(Scale(Theme.RowHeight), Font.Height + Scale(8));
        if (_rowHeightImages?.ImageSize.Height == height)
        {
            return;
        }

        ImageList? old = _rowHeightImages;
        _rowHeightImages = new ImageList { ImageSize = new Size(1, height) };
        SmallImageList = _rowHeightImages;
        old?.Dispose();
    }

    private void FitLastColumn()
    {
        if (!FillLastColumn || _fitting || Columns.Count == 0 || !IsHandleCreated)
        {
            return;
        }

        ColumnHeader last = Columns[Columns.Count - 1];
        if (_lastColumnMinWidth < 0)
        {
            _lastColumnMinWidth = last.Width;
        }

        int others = 0;
        for (int i = 0; i < Columns.Count - 1; i++)
        {
            others += Columns[i].Width;
        }

        int wanted = Math.Max(_lastColumnMinWidth, ClientSize.Width - others);
        if (wanted != last.Width)
        {
            _fitting = true;
            try
            {
                last.Width = wanted;
            }
            finally
            {
                _fitting = false;
            }
        }
    }

    private static TextFormatFlags Align(HorizontalAlignment? alignment) => alignment switch
    {
        HorizontalAlignment.Right => TextFormatFlags.Right,
        HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
        _ => TextFormatFlags.Left,
    };

    private int Scale(int logical) => InfoCardRenderer.Scale(logical, DeviceDpi);

    private sealed record ListSection(string Text, Color Accent);

    private sealed record RowAccent(Color Color, int Column);
}
