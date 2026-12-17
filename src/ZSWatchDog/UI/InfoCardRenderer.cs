namespace ZSWatchDog.UI;

/// <summary>
/// Measures and paints the content of an <see cref="InfoCard"/>: title with a state badge, summary, key / value
/// fields, an UPPERCASE section with longer text and a dim hint. Shared by the widget's info bubble
/// (<see cref="InfoPopupForm"/>) and the card panels in the windows (<see cref="InfoCardView"/>), so they look the same.
/// </summary>
internal static class InfoCardRenderer
{
    private const TextFormatFlags WrapFlags =
        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;

    private const TextFormatFlags LineFlags =
        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

    /// <summary>
    /// For measuring one line. Without EndEllipsis: measuring with it and an empty proposed size returns a
    /// truncated width, which cut the badge and the field names down to "zac…" and "Sp…".
    /// </summary>
    private const TextFormatFlags MeasureLineFlags =
        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    /// <summary>Width from which <see cref="InfoCardView"/> puts the fields and the section side by side.</summary>
    public const int TwoColumnMinWidth = 640;

    /// <summary>Paints the card background, the accent stripe on the left and the border, all with rounded corners.</summary>
    public static void DrawFrame(Graphics g, Color accent, Rectangle body, int dpi)
    {
        ArgumentNullException.ThrowIfNull(g);
        ThemePalette p = Theme.Current;
        System.Drawing.Drawing2D.SmoothingMode mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        RectangleF outline = new(body.X + 0.5f, body.Y + 0.5f, body.Width - 1f, body.Height - 1f);
        using System.Drawing.Drawing2D.GraphicsPath path = Theme.RoundedRectangle(outline, Scale(Theme.Radius, dpi));
        using (var fill = new SolidBrush(p.Surface))
        {
            g.FillPath(fill, path);
        }

        DrawStripe(g, path, accent, body, dpi);
        using (var border = new Pen(p.Border))
        {
            g.DrawPath(border, path);
        }

        g.SmoothingMode = mode;
    }

    /// <summary>State colour as a stripe along the left edge of <paramref name="body"/>, clipped to <paramref name="outline"/>.</summary>
    public static void DrawStripe(Graphics g, System.Drawing.Drawing2D.GraphicsPath outline, Color accent, Rectangle body, int dpi)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (accent.IsEmpty)
        {
            return;
        }

        using var brush = new SolidBrush(accent);
        System.Drawing.Drawing2D.GraphicsState state = g.Save();
        g.SetClip(outline);
        g.FillRectangle(brush, body.Left, body.Top, Scale(Theme.Stripe, dpi), body.Height);
        g.Restore(state);
    }

    /// <summary>Height of the card at the given body width.</summary>
    public static int Measure(Graphics g, InfoCard? card, int width, int dpi, bool twoColumns = false) =>
        Layout(g, card, new Rectangle(0, 0, width, 0), dpi, twoColumns, draw: false);

    /// <summary>Paints the content into <paramref name="body"/> (the frame is painted separately).</summary>
    public static void Draw(Graphics g, InfoCard? card, Rectangle body, int dpi, bool twoColumns = false) =>
        Layout(g, card, body, dpi, twoColumns, draw: true);

    private static int Layout(Graphics g, InfoCard? card, Rectangle body, int dpi, bool twoColumns, bool draw)
    {
        ArgumentNullException.ThrowIfNull(g);
        int padding = Scale(Theme.Padding, dpi);
        if (card is null)
        {
            return padding * 2;
        }

        ThemePalette p = Theme.Current;
        Font titleFont = Theme.TitleFont;
        Font textFont = Theme.TextFont;
        Font smallFont = Theme.SmallFont;
        int stripe = Scale(Theme.Stripe, dpi);
        int left = body.X + stripe + padding;
        int width = Math.Max(Scale(40, dpi), body.Width - stripe - 2 * padding);
        int y = body.Y + padding;

        // Title with the state badge on the right.
        int badgeWidth = 0;
        int titleHeight = titleFont.Height;
        if (card.Badge is { Length: > 0 } badge)
        {
            Size text = TextRenderer.MeasureText(g, badge, smallFont, new Size(int.MaxValue, int.MaxValue), MeasureLineFlags);
            int badgeHeight = smallFont.Height + Scale(4, dpi);
            badgeWidth = Math.Min(text.Width + Scale(14, dpi), width / 2);
            if (draw)
            {
                var pill = new Rectangle(left + width - badgeWidth, y + (titleHeight - badgeHeight) / 2, badgeWidth, badgeHeight);
                DrawPill(g, pill, card.Accent.IsEmpty ? p.StatusUnknown : card.Accent, badge, smallFont);
            }

            badgeWidth += Scale(Theme.Gap, dpi);
        }

        if (draw)
        {
            TextRenderer.DrawText(g, card.Title, titleFont,
                new Rectangle(left, y, width - badgeWidth, titleHeight), p.Foreground, LineFlags);
        }

        y += titleHeight;

        if (card.Summary is { Length: > 0 } summary)
        {
            y += Scale(Theme.SmallGap, dpi);
            y += DrawWrapped(g, draw, summary, textFont, p.DimForeground, left, y, width);
        }

        IReadOnlyList<KeyValuePair<string, string>> fields = card.Fields ?? [];
        bool hasSection = card.SectionText is { Length: > 0 };
        if (fields.Count > 0 || hasSection)
        {
            y += Scale(Theme.Gap, dpi);
            if (draw)
            {
                using var pen = new Pen(p.Separator);
                g.DrawLine(pen, left, y, left + width, y);
            }

            y += Scale(Theme.Gap, dpi);
        }

        if (twoColumns && fields.Count > 0 && hasSection)
        {
            // Fields on the left, the (usually longer) section on the right over the rest of the width.
            int gap = Scale(Theme.Padding * 2, dpi);
            int fieldsWidth = (width - gap) * 2 / 5;
            int fieldsHeight = LayoutFields(g, fields, left, y, fieldsWidth, dpi, draw);
            int sectionLeft = left + fieldsWidth + gap;
            if (draw)
            {
                using var pen = new Pen(p.Separator);
                int x = left + fieldsWidth + gap / 2;
                g.DrawLine(pen, x, y, x, y + Math.Max(fieldsHeight, LayoutSection(g, card, sectionLeft, y, width - fieldsWidth - gap, dpi, draw: false)));
            }

            int sectionHeight = LayoutSection(g, card, sectionLeft, y, width - fieldsWidth - gap, dpi, draw);
            y += Math.Max(fieldsHeight, sectionHeight);
        }
        else
        {
            if (fields.Count > 0)
            {
                y += LayoutFields(g, fields, left, y, width, dpi, draw);
            }

            if (hasSection)
            {
                if (fields.Count > 0)
                {
                    y += Scale(6, dpi);
                }

                y += LayoutSection(g, card, left, y, width, dpi, draw);
            }
        }

        if (card.Hint is { Length: > 0 } hint)
        {
            y += Scale(10, dpi);
            y += DrawWrapped(g, draw, hint, smallFont, p.DimForeground, left, y, width);
        }

        return y + padding - body.Y;
    }

    /// <summary>Key / value lines; all keys share one column. Returns the height.</summary>
    private static int LayoutFields(
        Graphics g, IReadOnlyList<KeyValuePair<string, string>> fields, int left, int top, int width, int dpi, bool draw)
    {
        ThemePalette p = Theme.Current;
        Font textFont = Theme.TextFont;
        Font smallFont = Theme.SmallFont;
        int keyWidth = fields.Max(f =>
            TextRenderer.MeasureText(g, f.Key, smallFont, new Size(int.MaxValue, int.MaxValue), MeasureLineFlags).Width) + Scale(12, dpi);
        keyWidth = Math.Min(keyWidth, width / 2);
        int y = top;
        foreach ((string key, string value) in fields)
        {
            int lineTop = y;
            if (draw && key.Length > 0)
            {
                // Align the smaller key font with the first line of the value.
                int offset = (textFont.Height - smallFont.Height) / 2;
                TextRenderer.DrawText(g, key, smallFont,
                    new Rectangle(left, lineTop + offset, keyWidth, smallFont.Height), p.DimForeground, LineFlags);
            }

            y += DrawWrapped(g, draw, value, textFont, p.Foreground, left + keyWidth, lineTop, width - keyWidth);
            y += Scale(Theme.SmallGap, dpi);
        }

        return y - top;
    }

    /// <summary>UPPERCASE section heading and its wrapped text. Returns the height.</summary>
    private static int LayoutSection(Graphics g, InfoCard card, int left, int top, int width, int dpi, bool draw)
    {
        ThemePalette p = Theme.Current;
        Font sectionFont = Theme.SectionFont;
        int y = top;
        if (card.SectionTitle is { Length: > 0 } sectionTitle)
        {
            if (draw)
            {
                TextRenderer.DrawText(g, sectionTitle.ToUpperInvariant(), sectionFont,
                    new Rectangle(left, y, width, sectionFont.Height), p.DimForeground, LineFlags);
            }

            y += sectionFont.Height + Scale(Theme.SmallGap, dpi);
        }

        y += DrawWrapped(g, draw, card.SectionText ?? string.Empty, Theme.TextFont, p.Foreground, left, y, width);
        return y - top;
    }

    /// <summary>Rounded pill in <paramref name="color"/> with centred text (state badge).</summary>
    public static void DrawPill(Graphics g, Rectangle pill, Color color, string text, Font font)
    {
        ArgumentNullException.ThrowIfNull(g);
        System.Drawing.Drawing2D.SmoothingMode mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var fill = new SolidBrush(color))
        using (System.Drawing.Drawing2D.GraphicsPath path = Theme.RoundedRectangle(pill, pill.Height / 2f))
        {
            g.FillPath(fill, path);
        }

        g.SmoothingMode = mode;
        TextRenderer.DrawText(g, text, font, pill, Theme.ContrastingText(color),
            LineFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private static int DrawWrapped(Graphics g, bool draw, string text, Font font, Color color, int x, int y, int width)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        Size size = TextRenderer.MeasureText(g, text, font, new Size(width, int.MaxValue), WrapFlags);
        if (draw)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, size.Height), color, WrapFlags);
        }

        return size.Height;
    }

    public static int Scale(int logical, int dpi) => (int)Math.Round(logical * dpi / 96.0);
}
