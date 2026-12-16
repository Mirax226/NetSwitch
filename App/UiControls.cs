using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace NetSwitch;

internal enum ButtonVariant { Default, Primary, Success, Danger }
internal enum AlertSeverity { Info, Warning, Danger }

internal static class UiDraw
{
    internal static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 0 || bounds.Height <= 0) return path;
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0) { path.AddRectangle(bounds); return path; }
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void DrawBadge(Graphics g, Rectangle cellBounds, string text, Font font, Color fill, Color foreground,
        bool leftAlign = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var measured = TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
        var padX = Math.Max(14, measured.Height);
        var width = Math.Min(cellBounds.Width - 10, Math.Max(60, measured.Width + padX));
        var height = Math.Min(cellBounds.Height - 8, Math.Max(22, measured.Height + 6));
        var x = leftAlign ? cellBounds.X + 8 : cellBounds.X + (cellBounds.Width - width) / 2;
        var y = cellBounds.Y + (cellBounds.Height - height) / 2;
        var rect = new Rectangle(x, y, width, height);
        using var path = RoundedRect(rect, height / 2);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        TextRenderer.DrawText(g, text, font, rect, foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    internal static void DrawScoreBar(Graphics g, Rectangle cellBounds, int? score, Font font, ThemePalette palette)
    {
        if (score is not { } value)
        {
            TextRenderer.DrawText(g, "—", font, cellBounds, palette.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var color = value >= 85 ? palette.Success : value >= 70 ? palette.Accent :
            value >= 50 ? palette.Warning : palette.Danger;
        var textH = Math.Max(16, cellBounds.Height / 2);
        var textRect = new Rectangle(cellBounds.X + 6, cellBounds.Y + 3, cellBounds.Width - 12, textH);
        TextRenderer.DrawText(g, value.ToString(), font, textRect, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        var barWidth = Math.Max(26, cellBounds.Width - 20);
        var barH = Math.Max(5, cellBounds.Height / 8);
        var barRect = new Rectangle(cellBounds.X + (cellBounds.Width - barWidth) / 2, cellBounds.Bottom - barH - 6, barWidth, barH);
        using var trackPath = RoundedRect(barRect, barH / 2);
        using var trackBrush = new SolidBrush(palette.Border);
        g.FillPath(trackBrush, trackPath);

        var fillWidth = Math.Max(barH, (int)Math.Round(barWidth * Math.Clamp(value, 0, 100) / 100.0));
        var fillRect = new Rectangle(barRect.X, barRect.Y, fillWidth, barRect.Height);
        using var fillPath = RoundedRect(fillRect, barH / 2);
        using var fillBrush = new SolidBrush(color);
        g.FillPath(fillBrush, fillPath);
    }

    internal static void DrawAdapterGlyph(Graphics g, Rectangle bounds, string kind, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = Math.Min(bounds.Width, bounds.Height) / 20f;
        using var pen = new Pen(color, Math.Max(1.4f, 1.7f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(color);
        var cx = bounds.X + bounds.Width / 2f;
        var cy = bounds.Y + bounds.Height / 2f;

        if (kind == "Wi-Fi")
        {
            g.DrawArc(pen, cx - 8 * s, cy - 6 * s, 16 * s, 14 * s, 220, 100);
            g.DrawArc(pen, cx - 5 * s, cy - 3 * s, 10 * s, 9 * s, 220, 100);
            g.FillEllipse(brush, cx - 1.6f * s, cy + 3.5f * s, 3.2f * s, 3.2f * s);
        }
        else if (kind == "USB tethering")
        {
            g.DrawLine(pen, cx - 6 * s, cy, cx + 6 * s, cy);
            g.DrawLine(pen, cx + 3 * s, cy - 3 * s, cx + 6 * s, cy);
            g.DrawLine(pen, cx + 3 * s, cy + 3 * s, cx + 6 * s, cy);
            g.DrawLine(pen, cx - 2 * s, cy, cx + 1 * s, cy - 4 * s);
            g.FillEllipse(brush, cx - 7.5f * s, cy - 2f * s, 4f * s, 4f * s);
            g.FillEllipse(brush, cx + 0.5f * s, cy - 5.5f * s, 3f * s, 3f * s);
        }
        else if (kind == "Mobile broadband")
        {
            for (var i = 0; i < 4; i++)
            {
                var h = (4 + i * 3) * s;
                g.FillRectangle(brush, cx + (-7 + i * 4) * s, cy + 6 * s - h, 2.5f * s, h);
            }
        }
        else
        {
            g.DrawRectangle(pen, cx - 6 * s, cy - 5 * s, 12 * s, 9 * s);
            g.DrawLine(pen, cx - 3 * s, cy - 5 * s, cx - 3 * s, cy - 1 * s);
            g.DrawLine(pen, cx, cy - 5 * s, cx, cy - 1 * s);
            g.DrawLine(pen, cx + 3 * s, cy - 5 * s, cx + 3 * s, cy - 1 * s);
            g.DrawLine(pen, cx, cy + 4 * s, cx, cy + 7 * s);
        }
    }
}

internal sealed class BrandBadge : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;

    internal BrandBadge()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(32, 32);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        var dim = ThemePalette.Scale(this, 32);
        Size = new Size(dim, dim);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Canvas);
        var rect = new Rectangle(1, 1, Width - 2, Height - 2);
        using var path = UiDraw.RoundedRect(rect, Math.Max(6, Width / 4));
        using var grad = new LinearGradientBrush(rect, palette.Accent, palette.Info, LinearGradientMode.ForwardDiagonal);
        g.FillPath(grad, path);

        var s = Width / 32f;
        using var pen = new Pen(Color.White, Math.Max(1.8f, 2.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(8 * s, 12.5f * s), new PointF(23 * s, 12.5f * s), new PointF(19 * s, 8.5f * s)]);
        g.DrawLines(pen, [new PointF(24 * s, 19.5f * s), new PointF(9 * s, 19.5f * s), new PointF(13 * s, 23.5f * s)]);
    }
}

internal sealed class CardPanel : Panel
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Radius { get; set; } = 10;

    internal CardPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = new(14, 12, 14, 12);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        ForeColor = theme.TextPrimary;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var parentBg = Parent?.BackColor ?? palette.Canvas;
        e.Graphics.Clear(parentBg);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, Radius));
        using var fill = new SolidBrush(palette.Surface);
        using var border = new Pen(palette.Border, 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);
    }
}

internal sealed class StatusPill : Control
{
    private Color fill = ThemePalette.DarkTheme.AccentSoft;
    private Color accent = ThemePalette.DarkTheme.Accent;
    private string label = "";

    internal StatusPill()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = new Font("Segoe UI Semibold", 8.5f);
        Height = 26;
        Width = 130;
        BackColor = Color.Transparent;
    }

    internal void SetState(string text, Color dotColor, Color background)
    {
        var size = TextRenderer.MeasureText(text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
        var targetH = Math.Max(ThemePalette.Scale(this, 26), size.Height + ThemePalette.Scale(this, 10));
        var targetW = Math.Max(ThemePalette.Scale(this, 88), size.Width + ThemePalette.Scale(this, 32));
        if (label == text && accent == dotColor && fill == background && Height == targetH && Width == targetW) return;
        label = text;
        accent = dotColor;
        fill = background;
        Height = targetH;
        Width = targetW;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiDraw.RoundedRect(rect, Height / 2);
        using var bg = new SolidBrush(fill);
        using var ring = new Pen(Color.FromArgb(65, accent), 1f);
        using var dot = new SolidBrush(accent);
        e.Graphics.FillPath(bg, path);
        e.Graphics.DrawPath(ring, path);
        var dotSize = ThemePalette.Scale(this, 7);
        var dotX = ThemePalette.Scale(this, 10);
        e.Graphics.FillEllipse(dot, dotX, (Height - dotSize) / 2, dotSize, dotSize);
        var textX = dotX + dotSize + ThemePalette.Scale(this, 6);
        var textRect = new Rectangle(textX, 0, Math.Max(10, Width - textX - ThemePalette.Scale(this, 8)), Height);
        TextRenderer.DrawText(e.Graphics, label, Font, textRect, accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal sealed class MetricCard : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private readonly string title;
    private string primary = "—";
    private string secondary = "";
    private Color stripe = ThemePalette.DarkTheme.Accent;
    private int? progress;
    private bool hovered;
    private readonly Font titleFont = new("Segoe UI Semibold", 8f);
    private readonly Font primaryFont = new("Segoe UI Semibold", 14f);
    private readonly Font secondaryFont = new("Segoe UI", 8.25f);

    internal MetricCard(string heading)
    {
        title = heading;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Fill;
        Margin = new(0, 0, 8, 0);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Canvas;
        Invalidate();
    }

    internal void SetData(string value, string detail, Color accentColor, int? progressPercent = null)
    {
        if (primary == value && secondary == detail && stripe == accentColor && progress == progressPercent) return;
        primary = value;
        secondary = detail;
        stripe = accentColor;
        progress = progressPercent;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Canvas);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 10));
        using var fill = new SolidBrush(palette.Surface);
        using var border = new Pen(hovered ? palette.BorderHover : palette.Border, 1f);
        g.FillPath(fill, path);
        g.DrawPath(border, path);

        var padX = ThemePalette.Scale(this, 13);
        var barW = Math.Max(3, ThemePalette.Scale(this, 3));
        var barPadY = Math.Max(10, Height / 6);
        var barRect = new Rectangle(1, barPadY, barW, Math.Max(12, Height - barPadY * 2));
        using var barPath = UiDraw.RoundedRect(barRect, barW);
        using var barBrush = new SolidBrush(stripe);
        g.FillPath(barBrush, barPath);

        var titleH = Math.Max(14, (int)(Height * 0.22));
        var subH = Math.Max(15, (int)(Height * 0.22));
        var topY = Math.Max(6, Height / 12);

        var titleRect = new Rectangle(padX, topY, Math.Max(20, Width - padX - 8), titleH);
        TextRenderer.DrawText(g, title.ToUpperInvariant(), titleFont, titleRect, palette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (progress is { } pct)
        {
            var barH = Math.Max(4, ThemePalette.Scale(this, 5));
            var subY = Height - subH - Math.Max(4, topY / 2);
            var barY = subY - barH - ThemePalette.Scale(this, 4);
            var valRect = new Rectangle(padX, titleRect.Bottom, Math.Max(20, Width - padX - 8), Math.Max(18, barY - titleRect.Bottom));
            TextRenderer.DrawText(g, primary, primaryFont, valRect, palette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var track = new Rectangle(padX, barY, Math.Max(20, Width - padX * 2), barH);
            using var trackPath = UiDraw.RoundedRect(track, barH / 2);
            using var trackBrush = new SolidBrush(palette.Border);
            g.FillPath(trackBrush, trackPath);
            var fillW = Math.Max(barH, (int)Math.Round(track.Width * Math.Clamp(pct, 0, 100) / 100.0));
            using var fillPath = UiDraw.RoundedRect(new Rectangle(track.X, track.Y, fillW, track.Height), barH / 2);
            g.FillPath(barBrush, fillPath);

            var subRect = new Rectangle(padX, subY, Math.Max(20, Width - padX - 8), subH);
            TextRenderer.DrawText(g, secondary, secondaryFont, subRect, palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else
        {
            var subY = Height - subH - Math.Max(6, topY / 2);
            var valRect = new Rectangle(padX, titleRect.Bottom, Math.Max(20, Width - padX - 8), Math.Max(20, subY - titleRect.Bottom));
            TextRenderer.DrawText(g, primary, primaryFont, valRect, palette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var subRect = new Rectangle(padX, subY, Math.Max(20, Width - padX - 8), subH);
            TextRenderer.DrawText(g, secondary, secondaryFont, subRect, palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { titleFont.Dispose(); primaryFont.Dispose(); secondaryFont.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class LatencySparkline : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private double?[] samples = [];
    private string caption = "LATENCY TREND";
    private string stats = "Waiting for samples…";
    private readonly Font titleFont = new("Segoe UI Semibold", 8f);
    private readonly Font statsFont = new("Segoe UI", 8f);

    internal LatencySparkline()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Fill;
        Margin = new(0);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Canvas;
        Invalidate();
    }

    internal void SetSamples(string adapterName, double?[] values)
    {
        var nextCaption = string.IsNullOrWhiteSpace(adapterName) ? "LATENCY TREND" : $"LATENCY • {adapterName.ToUpperInvariant()}";
        var valid = values.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        var nextStats = valid.Length == 0
            ? "Waiting for samples…"
            : $"Min {valid.Min():0} ms  •  Avg {valid.Average():0} ms  •  Max {valid.Max():0} ms";
        if (caption == nextCaption && stats == nextStats && samples.Length == values.Length &&
            samples.SequenceEqual(values)) return;
        caption = nextCaption;
        stats = nextStats;
        samples = values;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Canvas);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var cardPath = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 10));
        using var fill = new SolidBrush(palette.Surface);
        using var border = new Pen(palette.Border, 1f);
        g.FillPath(fill, cardPath);
        g.DrawPath(border, cardPath);

        var pad = ThemePalette.Scale(this, 12);
        var headerH = Math.Max(15, (int)(Height * 0.20));
        var footerH = Math.Max(15, (int)(Height * 0.20));
        TextRenderer.DrawText(g, caption, titleFont, new Rectangle(pad, 6, Math.Max(20, Width - pad * 2), headerH), palette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, stats, statsFont, new Rectangle(pad, Height - footerH - 5, Math.Max(20, Width - pad * 2), footerH), palette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var plotTop = 6 + headerH + 3;
        var plotBottom = Height - footerH - 8;
        var plot = new Rectangle(pad, plotTop, Math.Max(20, Width - pad * 2), Math.Max(14, plotBottom - plotTop));

        // Subtle horizontal guide lines
        using (var guidePen = new Pen(Color.FromArgb(palette.Dark ? 36 : 45, palette.Border), 1f) { DashStyle = DashStyle.Dot })
        {
            g.DrawLine(guidePen, plot.Left, plot.Top, plot.Right, plot.Top);
            g.DrawLine(guidePen, plot.Left, plot.Top + plot.Height / 2, plot.Right, plot.Top + plot.Height / 2);
            g.DrawLine(guidePen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        }

        var valid = samples.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        if (valid.Length < 2) return;

        var max = Math.Max(60.0, valid.Max() * 1.15);
        var min = Math.Max(0.0, valid.Min() * 0.85);
        var range = Math.Max(10.0, max - min);
        var points = new List<PointF>(samples.Length);
        var step = samples.Length > 1 ? (float)plot.Width / (samples.Length - 1) : plot.Width;
        for (var i = 0; i < samples.Length; i++)
        {
            if (samples[i] is not { } value) continue;
            var x = plot.Left + i * step;
            var normalized = (float)Math.Clamp((value - min) / range, 0, 1);
            var y = plot.Bottom - normalized * plot.Height;
            points.Add(new PointF(x, y));
        }

        if (points.Count < 2) return;
        using var areaPath = new GraphicsPath();
        areaPath.AddLines(points.ToArray());
        areaPath.AddLine(points[^1], new PointF(points[^1].X, plot.Bottom));
        areaPath.AddLine(new PointF(points[^1].X, plot.Bottom), new PointF(points[0].X, plot.Bottom));
        areaPath.CloseFigure();

        using var gradient = new LinearGradientBrush(plot,
            Color.FromArgb(palette.Dark ? 90 : 60, palette.Accent),
            Color.FromArgb(4, palette.Accent), LinearGradientMode.Vertical);
        g.FillPath(gradient, areaPath);

        using var linePen = new Pen(palette.Accent, 2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(linePen, points.ToArray());

        var last = points[^1];
        using var haloBrush = new SolidBrush(Color.FromArgb(65, palette.Accent));
        using var dotBrush = new SolidBrush(palette.Accent);
        g.FillEllipse(haloBrush, last.X - 6f, last.Y - 6f, 12f, 12f);
        g.FillEllipse(dotBrush, last.X - 3.2f, last.Y - 3.2f, 6.4f, 6.4f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { titleFont.Dispose(); statsFont.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class RoundedButton : Button
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private ButtonVariant variant = ButtonVariant.Default;
    private bool hovered;
    private bool pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ButtonVariant Variant
    {
        get => variant;
        set { if (variant != value) { variant = value; Invalidate(); } }
    }

    internal RoundedButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new(10, 4, 10, 4);
        MinimumSize = new(0, 32);
        Font = new Font("Segoe UI Semibold", 9f);
        DoubleBuffered = true;
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        MinimumSize = new Size(0, ThemePalette.Scale(this, 32));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Canvas);

        Color bg, fg, border;
        if (!Enabled && variant == ButtonVariant.Success)
        {
            // Keep active-state emerald badge crisp and legible even when non-clickable.
            bg = palette.SuccessSoft;
            fg = palette.Success;
            border = Color.FromArgb(140, palette.Success);
        }
        else if (!Enabled)
        {
            bg = palette.SurfaceAlt;
            fg = palette.TextMuted;
            border = palette.Border;
        }
        else
        {
            (bg, fg, border) = variant switch
            {
                ButtonVariant.Primary => (pressed ? palette.AccentHover : hovered ? palette.AccentHover : palette.Accent,
                    Color.White, palette.Accent),
                ButtonVariant.Success => (palette.SuccessSoft, palette.Success, palette.Success),
                ButtonVariant.Danger => (hovered ? palette.Danger : palette.DangerSoft,
                    hovered ? Color.White : palette.Danger, palette.Danger),
                _ => (pressed ? palette.Border : hovered ? palette.SurfaceHover : palette.Surface,
                    palette.TextPrimary, hovered ? palette.BorderHover : palette.Border)
            };
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 7));
        using var fill = new SolidBrush(bg);
        using var pen = new Pen(border, 1f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);

        TextRenderer.DrawText(g, Text, Font, rect, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal sealed class SegmentedBar : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private string[] items = [];
    private int selectedIndex;
    private int hoveredIndex = -1;

    internal event EventHandler? SelectedIndexChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            var clamped = items.Length == 0 ? -1 : Math.Clamp(value, 0, items.Length - 1);
            if (selectedIndex == clamped) return;
            selectedIndex = clamped;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal SegmentedBar(params string[] labels)
    {
        items = labels;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = new Font("Segoe UI Semibold", 8.75f);
        Cursor = Cursors.Hand;
        RecalcSize();
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        RecalcSize();
        Invalidate();
    }

    private void RecalcSize()
    {
        var pad = ThemePalette.Scale(this, 28);
        var totalW = 8;
        foreach (var label in items)
        {
            var sz = TextRenderer.MeasureText(label, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
            totalW += Math.Max(ThemePalette.Scale(this, 76), sz.Width + pad);
        }
        Size = new Size(Math.Max(ThemePalette.Scale(this, 180), totalW), ThemePalette.Scale(this, 32));
    }

    private Rectangle SegmentRect(int index)
    {
        if (items.Length == 0) return Rectangle.Empty;
        var inner = new Rectangle(3, 3, Math.Max(1, Width - 6), Math.Max(1, Height - 6));
        var segW = inner.Width / items.Length;
        var x = inner.X + index * segW;
        var w = index == items.Length - 1 ? inner.Right - x : segW;
        return new Rectangle(x, inner.Y, w, inner.Height);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = -1;
        for (var i = 0; i < items.Length; i++)
            if (SegmentRect(i).Contains(e.Location)) { hit = i; break; }
        if (hit != hoveredIndex) { hoveredIndex = hit; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoveredIndex != -1) { hoveredIndex = -1; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (SegmentRect(i).Contains(e.Location)) { SelectedIndex = i; break; }
            }
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Canvas);

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using var outerPath = UiDraw.RoundedRect(outer, ThemePalette.Scale(this, 8));
        using var bg = new SolidBrush(palette.SurfaceAlt);
        using var border = new Pen(palette.Border, 1f);
        g.FillPath(bg, outerPath);
        g.DrawPath(border, outerPath);

        for (var i = 0; i < items.Length; i++)
        {
            var rect = SegmentRect(i);
            if (i == selectedIndex)
            {
                using var pill = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 6));
                using var pillBrush = new SolidBrush(palette.Accent);
                g.FillPath(pillBrush, pill);
                TextRenderer.DrawText(g, items[i], Font, rect, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            else
            {
                if (i == hoveredIndex)
                {
                    using var hoverPill = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 6));
                    using var hoverBrush = new SolidBrush(palette.SurfaceHover);
                    g.FillPath(hoverBrush, hoverPill);
                }
                TextRenderer.DrawText(g, items[i], Font, rect, palette.TextSecondary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }
}

internal sealed class ToggleSwitch : CheckBox
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private bool hovered;

    internal ToggleSwitch()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Cursor = Cursors.Hand;
        Height = 26;
        Width = 260;
        Font = new Font("Segoe UI", 9.25f);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        ForeColor = theme.TextPrimary;
        Height = Math.Max(ThemePalette.Scale(this, 26), Font.Height + ThemePalette.Scale(this, 8));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Surface);

        var trackW = ThemePalette.Scale(this, 40);
        var trackH = ThemePalette.Scale(this, 22);
        var trackY = (Height - trackH) / 2;
        var trackRect = new Rectangle(1, trackY, trackW, trackH);
        using var trackPath = UiDraw.RoundedRect(trackRect, trackH / 2);

        var trackColor = Checked
            ? (hovered ? palette.AccentHover : palette.Accent)
            : (hovered ? palette.SurfaceHover : palette.SurfaceAlt);
        using var trackBrush = new SolidBrush(trackColor);
        using var trackPen = new Pen(Checked ? palette.Accent : palette.BorderHover, 1f);
        g.FillPath(trackBrush, trackPath);
        g.DrawPath(trackPen, trackPath);

        var knobPad = ThemePalette.Scale(this, 3);
        var knobSize = trackH - knobPad * 2;
        var knobX = Checked ? trackRect.Right - knobPad - knobSize : trackRect.Left + knobPad;
        using var knobBrush = new SolidBrush(Checked ? Color.White : palette.TextSecondary);
        g.FillEllipse(knobBrush, knobX, trackY + knobPad, knobSize, knobSize);

        var textX = trackRect.Right + ThemePalette.Scale(this, 10);
        var textRect = new Rectangle(textX, 0, Math.Max(20, Width - textX), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? palette.TextPrimary : palette.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal sealed class FluentTabControl : TabControl
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private readonly Font tabFont = new("Segoe UI Semibold", 9.25f);

    internal FluentTabControl()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SizeMode = TabSizeMode.Fixed;
        ItemSize = new Size(168, 34);
        Padding = new Point(12, 4);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        ItemSize = new Size(ThemePalette.Scale(this, 168), ThemePalette.Scale(this, 36));
        BackColor = theme.Canvas;
        foreach (TabPage page in TabPages)
        {
            page.BackColor = theme.Canvas;
            page.ForeColor = theme.TextPrimary;
        }
        Invalidate();
    }

    public override Rectangle DisplayRectangle
    {
        get
        {
            var top = ItemSize.Height + ThemePalette.Scale(this, 6);
            return new Rectangle(0, top, Math.Max(1, Width), Math.Max(1, Height - top));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(palette.Canvas);

        var stripBottom = ItemSize.Height + 2;
        using (var line = new Pen(palette.Border, 1f))
            g.DrawLine(line, 0, stripBottom, Width, stripBottom);

        for (var i = 0; i < TabCount; i++)
        {
            var rect = GetTabRect(i);
            var selected = i == SelectedIndex;
            if (selected)
            {
                var bgRect = new Rectangle(rect.X + 2, rect.Y + 2, Math.Max(10, rect.Width - 4), Math.Max(10, rect.Height - 2));
                using var path = UiDraw.RoundedRect(bgRect, ThemePalette.Scale(this, 6));
                using var fill = new SolidBrush(palette.Surface);
                g.FillPath(fill, path);

                var indH = Math.Max(2, ThemePalette.Scale(this, 3));
                var indRect = new Rectangle(rect.X + 12, stripBottom - indH + 1, Math.Max(12, rect.Width - 24), indH);
                using var indBrush = new SolidBrush(palette.Accent);
                g.FillRectangle(indBrush, indRect);
            }

            TextRenderer.DrawText(g, TabPages[i].Text, tabFont, rect,
                selected ? palette.TextPrimary : palette.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tabFont.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class AlertBanner : Panel
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private AlertSeverity severity = AlertSeverity.Info;
    private string messageText = "";
    private readonly RoundedButton actionButton = new() { Visible = false };
    private readonly Font messageFont = new("Segoe UI Semibold", 8.75f);
    private Action? onAction;

    internal AlertBanner()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Fill;
        Visible = false;
        actionButton.Click += (_, _) => onAction?.Invoke();
        Controls.Add(actionButton);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        actionButton.ApplyTheme(theme);
        RefreshColors();
    }

    internal void ShowAlert(AlertSeverity level, string message, string? actionText = null, Action? callback = null)
    {
        severity = level;
        messageText = message;
        onAction = callback;
        if (!string.IsNullOrWhiteSpace(actionText) && callback is not null)
        {
            actionButton.Text = actionText;
            actionButton.Variant = level == AlertSeverity.Danger ? ButtonVariant.Danger : ButtonVariant.Primary;
            actionButton.Visible = true;
        }
        else actionButton.Visible = false;
        Visible = true;
        PositionButton();
        RefreshColors();
    }

    internal void Clear()
    {
        if (!Visible) return;
        Visible = false;
        onAction = null;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        PositionButton();
    }

    private void PositionButton()
    {
        if (!actionButton.Visible) return;
        var pref = actionButton.GetPreferredSize(Size.Empty);
        var btnH = Math.Min(Height - 8, Math.Max(ThemePalette.Scale(this, 28), pref.Height));
        var btnW = Math.Max(ThemePalette.Scale(this, 88), pref.Width);
        actionButton.Bounds = new Rectangle(Math.Max(8, Width - btnW - ThemePalette.Scale(this, 10)), (Height - btnH) / 2, btnW, btnH);
    }

    private void RefreshColors()
    {
        var bg = severity switch
        {
            AlertSeverity.Danger => palette.BannerDangerBg,
            AlertSeverity.Warning => palette.BannerWarnBg,
            _ => palette.BannerInfoBg
        };
        BackColor = bg;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Canvas);
        var (bg, accent) = severity switch
        {
            AlertSeverity.Danger => (palette.BannerDangerBg, palette.Danger),
            AlertSeverity.Warning => (palette.BannerWarnBg, palette.Warning),
            _ => (palette.BannerInfoBg, palette.Accent)
        };
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 8));
        using var fill = new SolidBrush(bg);
        using var border = new Pen(Color.FromArgb(120, accent), 1f);
        g.FillPath(fill, path);
        g.DrawPath(border, path);

        using var barPath = UiDraw.RoundedRect(new Rectangle(1, 6, 4, Math.Max(8, Height - 12)), 2);
        using var barBrush = new SolidBrush(accent);
        g.FillPath(barBrush, barPath);

        var rightPad = actionButton.Visible ? actionButton.Width + ThemePalette.Scale(this, 20) : ThemePalette.Scale(this, 14);
        var textRect = new Rectangle(ThemePalette.Scale(this, 14), 0, Math.Max(20, Width - ThemePalette.Scale(this, 14) - rightPad), Height);
        TextRenderer.DrawText(g, messageText, messageFont, textRect, palette.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) messageFont.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class SmoothGrid : DataGridView
{
    private int hoveredRow = -1;
    private string emptyMessage = "";
    private Color emptyForeColor = Color.Gray;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int HoveredRowIndex => hoveredRow;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string EmptyMessage
    {
        get => emptyMessage;
        set { if (emptyMessage != value) { emptyMessage = value; Invalidate(); } }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color EmptyForeColor
    {
        get => emptyForeColor;
        set { if (emptyForeColor != value) { emptyForeColor = value; Invalidate(); } }
    }

    internal SmoothGrid()
    {
        DoubleBuffered = true;
        ReadOnly = true;
        MultiSelect = false;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        EnableHeadersVisualStyles = false;
        RowTemplate.Height = 46;
        ColumnHeadersHeight = 36;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = HitTest(e.X, e.Y);
        var next = hit.Type == DataGridViewHitTestType.Cell ? hit.RowIndex : -1;
        if (next != hoveredRow)
        {
            var prev = hoveredRow;
            hoveredRow = next;
            if (prev >= 0 && prev < RowCount) InvalidateRow(prev);
            if (hoveredRow >= 0 && hoveredRow < RowCount) InvalidateRow(hoveredRow);
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoveredRow >= 0 && hoveredRow < RowCount)
        {
            var prev = hoveredRow;
            hoveredRow = -1;
            InvalidateRow(prev);
        }
        else hoveredRow = -1;
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (RowCount == 0 && !string.IsNullOrWhiteSpace(emptyMessage))
        {
            var area = new Rectangle(16, ColumnHeadersHeight + 16, Math.Max(40, Width - 32), Math.Max(30, Height - ColumnHeadersHeight - 32));
            TextRenderer.DrawText(e.Graphics, emptyMessage, Font, area, emptyForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }
}
