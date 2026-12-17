namespace ZSWatchDog.UI;

/// <summary>
/// An <see cref="InfoCard"/> drawn as a rounded card inside a window, in the same style as the widget's info bubble.
/// Wide cards put the fields and the section side by side. Longer content scrolls; Ctrl+C or the context menu copies
/// <see cref="CopyText"/>.
/// </summary>
internal sealed class InfoCardView : ScrollableControl
{
    private readonly ContextMenuStrip _menu;
    private InfoCard? _card;
    private string _placeholder = string.Empty;

    public InfoCardView()
    {
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint | ControlStyles.Selectable,
            true);
        DoubleBuffered = true;
        TabStop = true;
        AutoScroll = true;
        BackColor = Theme.Current.Background;
        Font = Theme.TextFont;
        Theme.UseDarkScrollBars(this);

        _menu = new ContextMenuStrip();
        var copy = new ToolStripMenuItem("Kopírovať", null, (_, _) => Copy()) { ShortcutKeyDisplayString = "Ctrl+C" };
        _menu.Items.Add(copy);
        _menu.Opening += (_, e) => e.Cancel = string.IsNullOrEmpty(CopyText);
        Theme.StyleMenu(_menu);
        ContextMenuStrip = _menu;
    }

    /// <summary>Card to show; null shows <see cref="Placeholder"/>.</summary>
    public InfoCard? Card
    {
        get => _card;
        set
        {
            if (_card?.Signature == value?.Signature)
            {
                _card = value;
                return;
            }

            _card = value;
            UpdateScrollSize();
            Invalidate();
        }
    }

    /// <summary>Dim text shown inside an empty card (e.g. "Kliknite na záznam v zozname.").</summary>
    public string Placeholder
    {
        get => _placeholder;
        set
        {
            _placeholder = value ?? string.Empty;
            Invalidate();
        }
    }

    /// <summary>Plain text copied by Ctrl+C / Kopírovať.</summary>
    public string? CopyText { get; set; }

    /// <summary>Whether the fields and the section are side by side at the current width.</summary>
    private bool TwoColumns => ClientSize.Width >= Scale(InfoCardRenderer.TwoColumnMinWidth);

    /// <summary>Height the whole card needs at the current width (without scrolling).</summary>
    public int ContentHeight
    {
        get
        {
            if (_card is null)
            {
                return Scale(Theme.Padding) * 2 + Theme.TextFont.Height;
            }

            // Before the handle exists (window still being built) measure on the screen.
            using Graphics g = IsHandleCreated ? CreateGraphics() : Graphics.FromHwnd(IntPtr.Zero);
            return InfoCardRenderer.Measure(g, _card, CardWidth, DeviceDpi, TwoColumns);
        }
    }

    private int CardWidth => Math.Max(Scale(120), ClientSize.Width);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(Theme.Current.Background);
        g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
        var body = new Rectangle(0, 0, CardWidth, Math.Max(ContentHeight, ClientSize.Height));
        InfoCardRenderer.DrawFrame(g, _card?.Accent ?? Color.Empty, body, DeviceDpi);
        if (_card is null)
        {
            int padding = Scale(Theme.Padding);
            TextRenderer.DrawText(g, _placeholder, Theme.TextFont,
                Rectangle.Inflate(body, -padding - Scale(Theme.Stripe), -padding), Theme.Current.DimForeground,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
        }
        else
        {
            InfoCardRenderer.Draw(g, _card, body, DeviceDpi, TwoColumns);
        }

        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Theme.Current.Accent);
            using System.Drawing.Drawing2D.GraphicsPath path = Theme.RoundedRectangle(
                new RectangleF(0.5f, 0.5f, body.Width - 1f, body.Height - 1f), Scale(Theme.Radius));
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawPath(pen, path);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollSize();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyData is (Keys.Control | Keys.C) or (Keys.Control | Keys.Insert))
        {
            Copy();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menu.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Copy()
    {
        if (!string.IsNullOrEmpty(CopyText))
        {
            try
            {
                Clipboard.SetText(CopyText);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // The clipboard is held by another app; nothing to do.
            }
        }
    }

    private void UpdateScrollSize()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        // Scroll only vertically: the card always takes the visible width.
        int height = ContentHeight;
        Size wanted = height > ClientSize.Height ? new Size(0, height) : Size.Empty;
        if (AutoScrollMinSize != wanted)
        {
            AutoScrollMinSize = wanted;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateScrollSize();
    }

    private int Scale(int logical) => InfoCardRenderer.Scale(logical, DeviceDpi);
}
