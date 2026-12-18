namespace ZSWatchDog.UI;

/// <summary>Content of the info bubble shown when hovering an item of the floating widget.</summary>
/// <param name="Title">Bold heading (target name or Zscaler state).</param>
/// <param name="Accent">Colour of the state: the stripe on the left and the badge.</param>
/// <param name="Badge">Short state shown as a coloured pill next to the title, e.g. "zachytené · 7".</param>
/// <param name="Summary">One sentence explaining the state, under the title.</param>
/// <param name="Fields">Key / value lines (adapter, IP addresses, ...).</param>
/// <param name="SectionTitle">Heading of the longer text block, e.g. "Dôvod zaradenia".</param>
/// <param name="SectionText">Longer wrapped text, e.g. why the target got its route.</param>
/// <param name="Hint">What the mouse can do here, in small dim text at the bottom.</param>
internal sealed record InfoCard(
    string Title,
    Color Accent,
    string? Badge = null,
    string? Summary = null,
    IReadOnlyList<KeyValuePair<string, string>>? Fields = null,
    string? SectionTitle = null,
    string? SectionText = null,
    string? Hint = null)
{
    /// <summary>Text form used to tell whether the content changed (records compare lists by reference).</summary>
    public string Signature =>
        string.Join("\u001f",
            Title, Accent.ToArgb(), Badge, Summary,
            string.Join("\u001e", (Fields ?? []).Select(f => f.Key + "\u001d" + f.Value)),
            SectionTitle, SectionText, Hint);
}

/// <summary>
/// Dark, owner-drawn info bubble of the floating widget (replaces the WinForms tooltip).
/// It is owned by the widget, so Windows keeps it above the widget even when the widget re-asserts
/// its topmost position, and it is placed next to the hovered item at the widget's edge,
/// on the side with more room, always inside the working area of the widget's screen.
/// A comic-style pointer on the edge facing the widget points at the hovered item.
/// It never takes focus and lets the mouse pass through.
/// </summary>
internal sealed class InfoPopupForm : Form
{
    private const int BaseWidth = 340;          // logical pixels at 96 DPI
    private const int BaseRadius = Theme.Radius; // rounded corners of the body
    private const int BaseBeakDepth = 9;        // how far the pointer sticks out of the body
    private const int BaseBeakHalf = 8;         // half the width of the pointer's base
    private const int BaseBeakGap = 1;          // between the pointer's tip and the widget

    /// <summary>Edge of the bubble that faces the widget and carries the pointer.</summary>
    internal enum BeakSide
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    private InfoCard? _card;
    private string? _shownSignature;
    private Rectangle _shownAnchor;
    private Rectangle _body;                // client rectangle of the bubble without the pointer
    private BeakSide _beakSide = BeakSide.Left;
    private int _beakCenter;                // along the beak side, in body coordinates

    public InfoPopupForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Current.Surface;
        Opacity = 0.98;   // layered window: together with WS_EX_TRANSPARENT the mouse passes through
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Takes the colours of the current theme (the card itself is redrawn from <see cref="Theme.Current"/>).</summary>
    public void ApplyTheme()
    {
        BackColor = Theme.Current.Surface;
        Invalidate();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CsDropShadow = 0x00020000;
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= CsDropShadow;
            cp.ExStyle |= NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW |
                          NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    /// <summary>
    /// Shows <paramref name="card"/> next to <paramref name="anchor"/> (screen coordinates of the hovered item).
    /// With <paramref name="besideHorizontally"/> the bubble goes left or right of <paramref name="widget"/>
    /// (list and vertical strip), otherwise above or below it (horizontal strip).
    /// </summary>
    public void ShowCard(InfoCard card, Rectangle anchor, Rectangle widget, bool besideHorizontally)
    {
        ArgumentNullException.ThrowIfNull(card);

        string signature = card.Signature;
        if (Visible && signature == _shownSignature && anchor == _shownAnchor)
        {
            return;
        }

        _card = card;
        _shownSignature = signature;
        _shownAnchor = anchor;

        Screen screen = Screen.FromRectangle(widget);
        Size body = Measure();
        int depth = Scale(BaseBeakDepth);
        int gap = depth + Scale(BaseBeakGap);
        (Point bodyLocation, BeakSide side) = Place(body, anchor, widget, screen.WorkingArea, besideHorizontally, gap);

        // The window also holds the pointer between the body and the widget.
        Rectangle window = side switch
        {
            BeakSide.Left => new Rectangle(bodyLocation.X - depth, bodyLocation.Y, body.Width + depth, body.Height),
            BeakSide.Right => new Rectangle(bodyLocation.X, bodyLocation.Y, body.Width + depth, body.Height),
            BeakSide.Top => new Rectangle(bodyLocation.X, bodyLocation.Y - depth, body.Width, body.Height + depth),
            _ => new Rectangle(bodyLocation.X, bodyLocation.Y, body.Width, body.Height + depth),
        };
        _body = new Rectangle(bodyLocation.X - window.X, bodyLocation.Y - window.Y, body.Width, body.Height);
        _beakSide = side;

        // Point at the middle of the hovered item, but keep the pointer off the rounded corners.
        int margin = Scale(BaseRadius) + Scale(BaseBeakHalf);
        bool vertical = side is BeakSide.Left or BeakSide.Right;
        int target = vertical
            ? anchor.Top + anchor.Height / 2 - bodyLocation.Y
            : anchor.Left + anchor.Width / 2 - bodyLocation.X;
        int length = vertical ? body.Height : body.Width;
        _beakCenter = Math.Clamp(target, margin, Math.Max(margin, length - margin));

        Bounds = window;
        UpdateShape();
        Invalidate();

        if (!Visible)
        {
            Show(Owner);
        }

        BringAboveOwner();
    }

    /// <summary>Hides the bubble; the next <see cref="ShowCard"/> shows it again.</summary>
    public void HideCard()
    {
        _shownSignature = null;
        if (Visible)
        {
            Hide();
        }
    }

    /// <summary>Puts the bubble back on top after the widget re-asserted its own topmost position.</summary>
    public void BringAboveOwner()
    {
        if (IsHandleCreated && Visible)
        {
            NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// Top-left corner of the bubble body and the edge facing the widget: at the widget's edge on the side
    /// with more room, aligned with the hovered item, then clamped into the working area so it never leaves
    /// the screen. <paramref name="gap"/> leaves room for the pointer.
    /// </summary>
    internal static (Point Location, BeakSide Side) Place(
        Size size, Rectangle anchor, Rectangle widget, Rectangle area, bool besideHorizontally, int gap)
    {
        int x;
        int y;
        BeakSide side;
        if (besideHorizontally)
        {
            int roomRight = area.Right - widget.Right - gap;
            int roomLeft = widget.Left - area.Left - gap;
            bool right = roomRight >= size.Width || roomRight >= roomLeft;
            x = right ? widget.Right + gap : widget.Left - gap - size.Width;
            y = anchor.Top + anchor.Height / 2 - Math.Min(size.Height / 2, Math.Max(anchor.Height, 24));
            side = right ? BeakSide.Left : BeakSide.Right;
        }
        else
        {
            int roomBelow = area.Bottom - widget.Bottom - gap;
            int roomAbove = widget.Top - area.Top - gap;
            bool below = roomBelow >= size.Height || roomBelow >= roomAbove;
            y = below ? widget.Bottom + gap : widget.Top - gap - size.Height;
            x = anchor.Left + anchor.Width / 2 - Math.Min(size.Width / 2, Math.Max(anchor.Width, 32));
            side = below ? BeakSide.Top : BeakSide.Bottom;
        }

        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - size.Width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
        return (new Point(x, y), side);
    }

    /// <summary>Outline of the bubble: rounded body plus the pointer, in client coordinates.</summary>
    private System.Drawing.Drawing2D.GraphicsPath Outline(float inset)
    {
        RectangleF r = RectangleF.Inflate(_body, -inset, -inset);
        float d = Scale(BaseRadius) * 2f;
        float half = Scale(BaseBeakHalf);
        float depth = Scale(BaseBeakDepth) + inset;
        float c = _beakCenter;
        var path = new System.Drawing.Drawing2D.GraphicsPath();

        // Clockwise from the top-left corner; the pointer is inserted on its edge.
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        if (_beakSide == BeakSide.Top)
        {
            path.AddLine(r.Left + c - half, r.Top, r.Left + c, r.Top - depth);
            path.AddLine(r.Left + c, r.Top - depth, r.Left + c + half, r.Top);
        }

        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        if (_beakSide == BeakSide.Right)
        {
            path.AddLine(r.Right, r.Top + c - half, r.Right + depth, r.Top + c);
            path.AddLine(r.Right + depth, r.Top + c, r.Right, r.Top + c + half);
        }

        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        if (_beakSide == BeakSide.Bottom)
        {
            path.AddLine(r.Left + c + half, r.Bottom, r.Left + c, r.Bottom + depth);
            path.AddLine(r.Left + c, r.Bottom + depth, r.Left + c - half, r.Bottom);
        }

        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        if (_beakSide == BeakSide.Left)
        {
            path.AddLine(r.Left, r.Top + c + half, r.Left - depth, r.Top + c);
            path.AddLine(r.Left - depth, r.Top + c, r.Left, r.Top + c - half);
        }

        path.CloseFigure();
        return path;
    }

    /// <summary>Cuts the window to the bubble's outline (the corners and the area around the pointer are see-through).</summary>
    private void UpdateShape()
    {
        using System.Drawing.Drawing2D.GraphicsPath path = Outline(-0.5f);
        Region? old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    private int Scale(int logical) => (int)Math.Round(logical * DeviceDpi / 96.0);

    private Size Measure()
    {
        using Graphics g = CreateGraphics();
        int width = Scale(BaseWidth);
        return new Size(width, InfoCardRenderer.Measure(g, _card, width, DeviceDpi));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using System.Drawing.Drawing2D.GraphicsPath outline = Outline(0.5f);

        // State colour as a stripe along the left edge of the body.
        if (_card is { } card)
        {
            InfoCardRenderer.DrawStripe(g, outline, card.Accent, _body, DeviceDpi);
        }

        InfoCardRenderer.Draw(g, _card, _body, DeviceDpi);

        using var border = new Pen(Theme.Current.Border);
        g.DrawPath(border, outline);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _shownSignature = null;   // re-measure on the next ShowCard
    }
}
