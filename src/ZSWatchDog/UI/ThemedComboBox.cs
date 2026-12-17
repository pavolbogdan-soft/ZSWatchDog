namespace ZSWatchDog.UI;

/// <summary>
/// Drop-down list (no typing) in the app's theme. The items are owner-drawn and the frame with the arrow button
/// is painted over after Windows, because a standard ComboBox keeps a light button in every FlatStyle.
/// </summary>
internal sealed class ThemedComboBox : ComboBox
{
    private const int WM_PAINT = 0x000F;

    public ThemedComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        ApplyTheme();
    }

    /// <summary>Re-reads colours and fonts from <see cref="Theme.Current"/>.</summary>
    public void ApplyTheme()
    {
        BackColor = Theme.Current.Surface;
        ForeColor = Theme.Current.Foreground;
        Font = Theme.TextFont;
        ItemHeight = Font.Height + InfoCardRenderer.Scale(6, DeviceDpi);
        Invalidate();
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        ThemePalette p = Theme.Current;
        bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool selected = !edit && (e.State & DrawItemState.Selected) != 0;
        using (var fill = new SolidBrush(selected ? p.Selection : p.Surface))
        {
            e.Graphics.FillRectangle(fill, e.Bounds);
        }

        if (e.Index >= 0 && e.Index < Items.Count)
        {
            Rectangle text = Rectangle.Inflate(e.Bounds, -InfoCardRenderer.Scale(4, DeviceDpi), 0);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, Enabled ? p.Foreground : p.DisabledForeground,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT && IsHandleCreated)
        {
            PaintFrame();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    private void PaintFrame()
    {
        ThemePalette p = Theme.Current;
        using Graphics g = Graphics.FromHwnd(Handle);
        Rectangle r = ClientRectangle;
        bool hot = Focused || ClientRectangle.Contains(PointToClient(Cursor.Position));

        // Space between the frame and the item drawn by OnDrawItem.
        using (var inner = new Pen(p.Surface, 2))
        {
            g.DrawRectangle(inner, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
        }

        int buttonWidth = SystemInformation.VerticalScrollBarWidth;
        var button = new Rectangle(r.Right - buttonWidth - 1, r.Top + 1, buttonWidth, r.Height - 2);
        using (var fill = new SolidBrush(hot ? p.Hover : p.Surface))
        {
            g.FillRectangle(fill, button);
        }

        Theme.DrawChevron(g, Enabled ? p.Foreground : p.DisabledForeground, button, up: false);
        using var border = new Pen(Focused ? p.Accent : p.Border);
        g.DrawRectangle(border, r.X, r.Y, r.Width - 1, r.Height - 1);
    }
}
