using System.ComponentModel;
using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal enum ButtonVariant { Default, Primary, Success, Danger, Ghost }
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
        using var ring = new Pen(Color.FromArgb(28, foreground), 1f);
        g.FillPath(brush, path);
        g.DrawPath(ring, path);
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

    internal static Color AdapterTint(string kind, ThemePalette palette, bool online = true)
    {
        if (!online) return palette.TextMuted;
        return kind switch
        {
            "Wi-Fi" => palette.Success,
            "Mobile broadband" => palette.Info,
            "USB tethering" => palette.Dark ? Color.FromArgb(6, 182, 212) : Color.FromArgb(8, 145, 178),
            _ => palette.Accent
        };
    }

    internal static void DrawAdapterTile(Graphics g, Rectangle bounds, string kind, Color tint, ThemePalette palette, bool hero = false)
    {
        if (bounds.Width <= 4 || bounds.Height <= 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        var radius = Math.Max(6, (int)Math.Round(bounds.Width * 0.28));
        using var tilePath = RoundedRect(bounds, radius);

        // Soft ambient radial glow inside the glass squircle
        if (palette.Dark)
        {
            using var radPath = new GraphicsPath();
            radPath.AddEllipse(bounds.X - bounds.Width * 0.15f, bounds.Y - bounds.Height * 0.15f, bounds.Width * 1.3f, bounds.Height * 1.3f);
            using var pgb = new PathGradientBrush(radPath)
            {
                CenterColor = Color.FromArgb(hero ? 64 : 44, tint),
                SurroundColors = [Color.FromArgb(0, tint)]
            };
            var prevClip = g.Clip;
            g.SetClip(tilePath, CombineMode.Intersect);
            g.FillPath(pgb, radPath);
            g.Clip = prevClip;
        }

        // Translucent vertical glass fill
        var topFill = Color.FromArgb(palette.Dark ? (hero ? 52 : 38) : (hero ? 34 : 24), tint);
        var botFill = Color.FromArgb(palette.Dark ? (hero ? 20 : 14) : (hero ? 14 : 10), tint);
        using (var fill = new LinearGradientBrush(bounds, topFill, botFill, LinearGradientMode.Vertical))
            g.FillPath(fill, tilePath);

        // Subtle inner top specular hairline
        if (bounds.Width >= 20)
        {
            var inset = Math.Max(4, radius - 1);
            using var sheen = new Pen(Color.FromArgb(palette.Dark ? 68 : 135, Color.White), 1f);
            g.DrawLine(sheen, bounds.X + inset, bounds.Y + 1, bounds.Right - inset, bounds.Y + 1);
        }

        // Luminous gradient border rim
        var topRim = Color.FromArgb(palette.Dark ? (hero ? 175 : 120) : (hero ? 120 : 90), tint);
        var botRim = Color.FromArgb(palette.Dark ? (hero ? 62 : 44) : (hero ? 55 : 40), tint);
        using (var rimBrush = new LinearGradientBrush(bounds, topRim, botRim, LinearGradientMode.Vertical))
        using (var rimPen = new Pen(rimBrush, hero ? 1.25f : 1f))
            g.DrawPath(rimPen, tilePath);

        // Centered crisp vector glyph (62% of tile size)
        var glyphDim = Math.Max(14, (int)Math.Round(bounds.Width * 0.62));
        var glyphRect = new Rectangle(
            bounds.X + (bounds.Width - glyphDim) / 2,
            bounds.Y + (bounds.Height - glyphDim) / 2,
            glyphDim, glyphDim);
        var glyphFg = palette.Dark
            ? UiAnimator.LerpColor(tint, Color.White, hero ? 0.90f : 0.78f)
            : tint;
        DrawAdapterGlyph(g, glyphRect, kind, glyphFg, palette.Dark && hero ? tint : null);
    }

    internal static void DrawAdapterGlyph(Graphics g, Rectangle bounds, string kind, Color color, Color? glowColor = null)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        var s = Math.Min(bounds.Width, bounds.Height) / 24f;
        var cx = bounds.X + bounds.Width / 2f;
        var cy = bounds.Y + bounds.Height / 2f;
        var stroke = Math.Clamp(2.1f * s, 1.5f, 4.0f);

        using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);

        if (kind == "Wi-Fi")
        {
            // True concentric circular arcs centered on the exact dot center
            var dotY = cy + 6.4f * s;
            var dotR = Math.Max(1.35f, 1.9f * s);
            float[] radii = [5.4f * s, 9.0f * s, 12.6f * s];
            float[] sweeps = [84f, 90f, 96f];

            if (glowColor is { } glow)
            {
                using var glowPen = new Pen(Color.FromArgb(68, glow), stroke * 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var glowBrush = new SolidBrush(Color.FromArgb(72, glow));
                for (var i = 0; i < radii.Length; i++)
                {
                    var r = radii[i];
                    var sweep = sweeps[i];
                    g.DrawArc(glowPen, cx - r, dotY - r, r * 2f, r * 2f, 270f - sweep / 2f, sweep);
                }
                g.FillEllipse(glowBrush, cx - dotR * 1.6f, dotY - dotR * 1.6f, dotR * 3.2f, dotR * 3.2f);
            }

            for (var i = 0; i < radii.Length; i++)
            {
                var r = radii[i];
                var sweep = sweeps[i];
                g.DrawArc(pen, cx - r, dotY - r, r * 2f, r * 2f, 270f - sweep / 2f, sweep);
            }
            g.FillEllipse(brush, cx - dotR, dotY - dotR, dotR * 2f, dotR * 2f);
        }
        else if (kind == "USB tethering")
        {
            // Sleek vertical USB trident matching modern Fluent icon proportions
            var thinStroke = Math.Clamp(1.85f * s, 1.35f, 3.4f);
            using var usbPen = new Pen(color, thinStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            var botY = cy + 7.2f * s;
            var topY = cy - 7.8f * s;

            if (glowColor is { } glow)
            {
                using var glowPen = new Pen(Color.FromArgb(60, glow), thinStroke * 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(glowPen, cx, botY, cx, topY + 2.5f * s);
            }

            // Main vertical stem + top arrowhead
            g.DrawLine(usbPen, cx, botY - 1.5f * s, cx, topY + 2.6f * s);
            PointF[] arrow =
            [
                new(cx, topY - 1.0f * s),
                new(cx - 2.6f * s, topY + 3.2f * s),
                new(cx + 2.6f * s, topY + 3.2f * s)
            ];
            g.FillPolygon(brush, arrow);

            // Bottom circle node
            var botR = Math.Max(1.4f, 2.0f * s);
            g.FillEllipse(brush, cx - botR, botY - botR, botR * 2f, botR * 2f);

            // Left curved branch -> circle
            using (var leftBranch = new GraphicsPath())
            {
                leftBranch.AddBezier(
                    cx, cy + 3.4f * s,
                    cx - 4.8f * s, cy + 2.0f * s,
                    cx - 5.2f * s, cy - 0.8f * s,
                    cx - 5.2f * s, cy - 2.4f * s);
                g.DrawPath(usbPen, leftBranch);
            }
            var leftR = Math.Max(1.2f, 1.65f * s);
            g.FillEllipse(brush, cx - 5.2f * s - leftR, cy - 2.6f * s - leftR, leftR * 2f, leftR * 2f);

            // Right curved branch -> rounded square
            using (var rightBranch = new GraphicsPath())
            {
                rightBranch.AddBezier(
                    cx, cy + 1.2f * s,
                    cx + 4.8f * s, cy - 0.2f * s,
                    cx + 5.2f * s, cy - 2.4f * s,
                    cx + 5.2f * s, cy - 3.8f * s);
                g.DrawPath(usbPen, rightBranch);
            }
            var sq = Math.Max(2.4f, 3.0f * s);
            var sqRect = Rectangle.Round(new RectangleF(cx + 5.2f * s - sq / 2f, cy - 4.2f * s - sq / 2f, sq, sq));
            using var sqPath = RoundedRect(sqRect, Math.Max(1, (int)Math.Round(0.7f * s)));
            g.FillPath(brush, sqPath);
        }
        else if (kind == "Mobile broadband")
        {
            // 4 ascending rounded pill signal bars
            var barW = Math.Max(2f, 2.8f * s);
            var gap = Math.Max(1.2f, 1.8f * s);
            var totalW = barW * 4f + gap * 3f;
            var startX = cx - totalW / 2f;
            var baseY = cy + 7.8f * s;
            float[] heights = [5.2f * s, 8.8f * s, 12.4f * s, 16.0f * s];
            for (var i = 0; i < 4; i++)
            {
                var h = Math.Max(3f, heights[i]);
                var barRect = Rectangle.Round(new RectangleF(startX + i * (barW + gap), baseY - h, barW, h));
                using var barPath = RoundedRect(barRect, Math.Max(1, barRect.Width / 2));
                if (glowColor is { } glow)
                {
                    using var gb = new SolidBrush(Color.FromArgb(55, glow));
                    g.FillPath(gb, barPath);
                }
                g.FillPath(brush, barPath);
            }
        }
        else
        {
            // Authentic rounded RJ-45 Ethernet port silhouette with notched bottom + 5 top contact pins
            var outerW = 17.6f * s;
            var outerH = 14.6f * s;
            var outerRect = Rectangle.Round(new RectangleF(cx - outerW / 2f, cy - outerH / 2f, outerW, outerH));
            var outerRadius = Math.Max(2, (int)Math.Round(2.6f * s));
            using var outerPath = RoundedRect(outerRect, outerRadius);
            using var framePen = new Pen(color, Math.Clamp(1.8f * s, 1.35f, 3.2f)) { LineJoin = LineJoin.Round };

            if (glowColor is { } glow)
            {
                using var glowPen = new Pen(Color.FromArgb(58, glow), Math.Clamp(3.6f * s, 2.6f, 6.0f)) { LineJoin = LineJoin.Round };
                g.DrawPath(glowPen, outerPath);
            }
            g.DrawPath(framePen, outerPath);

            // Bottom-center RJ-45 latch notch
            var notchW = 6.2f * s;
            var notchH = 2.6f * s;
            var notchRect = Rectangle.Round(new RectangleF(cx - notchW / 2f, outerRect.Bottom - notchH - 0.5f * s, notchW, notchH));
            g.FillRectangle(brush, notchRect);

            // 5 crisp evenly spaced top gold/accent pins
            var pinStroke = Math.Clamp(1.35f * s, 1.0f, 2.4f);
            using var pinPen = new Pen(color, pinStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var pinTop = outerRect.Top + Math.Max(2f, 2.4f * s);
            var pinBot = pinTop + Math.Max(2.5f, 3.8f * s);
            for (var i = -2; i <= 2; i++)
            {
                var px = cx + i * 2.55f * s;
                g.DrawLine(pinPen, px, pinTop, px, pinBot);
            }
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
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);
        var rect = new Rectangle(1, 1, Width - 2, Height - 2);
        var radius = Math.Max(7, Width / 4);
        using var path = UiDraw.RoundedRect(rect, radius);
        using var grad = new LinearGradientBrush(rect, palette.Accent, palette.Info, LinearGradientMode.ForwardDiagonal);
        g.FillPath(grad, path);

        // Subtle glass specular sheen on top half
        var sheenRect = new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height / 2);
        using var sheenPath = UiDraw.RoundedRect(sheenRect, Math.Max(4, radius - 2));
        using var sheen = new LinearGradientBrush(sheenRect, Color.FromArgb(65, Color.White), Color.FromArgb(0, Color.White), LinearGradientMode.Vertical);
        g.FillPath(sheen, sheenPath);

        var s = Width / 32f;
        using var pen = new Pen(Color.White, Math.Max(1.8f, 2.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(8 * s, 12.5f * s), new PointF(23 * s, 12.5f * s), new PointF(19 * s, 8.5f * s)]);
        g.DrawLines(pen, [new PointF(24 * s, 19.5f * s), new PointF(9 * s, 19.5f * s), new PointF(13 * s, 23.5f * s)]);
    }
}

internal static class BrandIcons
{
    internal static Icon? LoadAppIcon()
    {
        try
        {
            using var stream = typeof(BrandBadge).Assembly.GetManifestResourceStream("NetSwitch.ico");
            if (stream is not null) return new Icon(stream);
        }
        catch { }
        try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch { return null; }
    }

    internal static Icon CreateTrayIcon(Color statusColor, bool colorBackground = false)
    {
        using var bitmap = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        var rect = new Rectangle(1, 1, 29, 29);
        using var path = UiDraw.RoundedRect(rect, 8);
        var gradStart = colorBackground
            ? Color.FromArgb(255, Math.Min(255, statusColor.R + 28), Math.Min(255, statusColor.G + 28), Math.Min(255, statusColor.B + 28))
            : ThemePalette.DarkTheme.Accent;
        var gradEnd = colorBackground
            ? Color.FromArgb(255, Math.Max(0, statusColor.R - 24), Math.Max(0, statusColor.G - 24), Math.Max(0, statusColor.B - 24))
            : ThemePalette.DarkTheme.Info;
        using var grad = new LinearGradientBrush(rect, gradStart, gradEnd, LinearGradientMode.ForwardDiagonal);
        g.FillPath(grad, path);

        var sheenRect = new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height / 2);
        using var sheenPath = UiDraw.RoundedRect(sheenRect, 6);
        using var sheen = new LinearGradientBrush(sheenRect, Color.FromArgb(65, Color.White), Color.FromArgb(0, Color.White), LinearGradientMode.Vertical);
        g.FillPath(sheen, sheenPath);

        using var pen = new Pen(Color.White, 2.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(8f, 12.5f), new PointF(23f, 12.5f), new PointF(19f, 8.5f)]);
        g.DrawLines(pen, [new PointF(24f, 19.5f), new PointF(9f, 19.5f), new PointF(13f, 23.5f)]);

        if (!colorBackground)
        {
            using var ringBrush = new SolidBrush(Color.FromArgb(240, 12, 17, 28));
            using var dotBrush = new SolidBrush(statusColor);
            g.FillEllipse(ringBrush, 19, 19, 13, 13);
            g.FillEllipse(dotBrush, 21, 21, 9, 9);
        }

        var handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}

internal sealed class CardPanel : Panel
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private bool probing;
    private float shimmerPhase;
    private System.Windows.Forms.Timer? shimmerTimer;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Radius { get; set; } = 10;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsProbing
    {
        get => probing;
        set
        {
            if (probing == value) return;
            probing = value;
            if (probing && Visible)
            {
                shimmerTimer ??= CreateShimmerTimer();
                shimmerTimer.Start();
            }
            else
            {
                shimmerTimer?.Stop();
                shimmerPhase = 0f;
            }
            Invalidate();
        }
    }

    internal CardPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = new(14, 12, 14, 12);
    }

    private System.Windows.Forms.Timer CreateShimmerTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = 24 };
        t.Tick += (_, _) =>
        {
            if (!Visible || !probing || FindForm() is { Visible: false } or { WindowState: FormWindowState.Minimized })
            {
                t.Stop();
                return;
            }
            shimmerPhase = (shimmerPhase + 0.032f) % 1.4f;
            Invalidate(new Rectangle(0, 0, Width, 6));
        };
        return t;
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
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var parentBg = Parent?.BackColor ?? palette.Canvas;
        g.Clear(parentBg);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        var r = ThemePalette.Scale(this, Radius);
        using var path = UiDraw.RoundedRect(rect, r);
        using (var fill = new LinearGradientBrush(rect, palette.SurfaceSheen, palette.Surface, LinearGradientMode.Vertical))
            g.FillPath(fill, path);

        // Subtle inner top highlight for glass depth
        if (palette.Dark && Width > 24)
        {
            using var topSheen = new Pen(Color.FromArgb(24, Color.White), 1f);
            g.DrawLine(topSheen, r, 1, Width - r, 1);
        }

        using var border = new Pen(palette.Border, 1f);
        g.DrawPath(border, path);

        // Animated 2px live-probing sweep shimmer along the top edge
        if (probing && Width > 60)
        {
            if (shimmerTimer is not { Enabled: true } && Visible && FindForm() is { Visible: true, WindowState: not FormWindowState.Minimized })
            {
                shimmerTimer ??= CreateShimmerTimer();
                shimmerTimer.Start();
            }
            var barW = Math.Max(60, Width / 4);
            var x = (int)((Width + barW) * (shimmerPhase / 1.4f)) - barW;
            var clipRect = new Rectangle(r, 1, Math.Max(10, Width - r * 2), 3);
            var prevClip = g.Clip;
            g.SetClip(clipRect);
            var sweepRect = new Rectangle(x, 1, barW, 3);
            using var sweep = new LinearGradientBrush(sweepRect,
                Color.FromArgb(0, palette.Accent),
                Color.FromArgb(220, palette.AccentLight), LinearGradientMode.Horizontal);
            var blend = new ColorBlend
            {
                Colors = [Color.FromArgb(0, palette.Accent), Color.FromArgb(230, palette.AccentLight), Color.FromArgb(0, palette.Accent)],
                Positions = [0f, 0.5f, 1f]
            };
            sweep.InterpolationColors = blend;
            g.FillRectangle(sweep, sweepRect);
            g.Clip = prevClip;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) shimmerTimer?.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class StatusPill : Control
{
    private Color fill = ThemePalette.DarkTheme.AccentSoft;
    private Color accent = ThemePalette.DarkTheme.Accent;
    private string label = "";
    private bool pulseEnabled;
    private float pulsePhase;
    private System.Windows.Forms.Timer? pulseTimer;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool PulseEnabled
    {
        get => pulseEnabled;
        set
        {
            if (pulseEnabled == value) return;
            pulseEnabled = value;
            UpdatePulseTimer();
            Invalidate();
        }
    }

    internal StatusPill()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = new Font("Segoe UI Semibold", 8.5f);
        Height = 26;
        Width = 130;
        BackColor = Color.Transparent;
    }

    private void UpdatePulseTimer()
    {
        if (pulseEnabled && Visible)
        {
            pulseTimer ??= CreatePulseTimer();
            if (!pulseTimer.Enabled) pulseTimer.Start();
        }
        else
        {
            pulseTimer?.Stop();
            pulsePhase = 0f;
        }
    }

    private System.Windows.Forms.Timer CreatePulseTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = 40 };
        t.Tick += (_, _) =>
        {
            if (!Visible || !pulseEnabled || FindForm() is { Visible: false } or { WindowState: FormWindowState.Minimized })
            {
                t.Stop();
                return;
            }
            pulsePhase = (pulsePhase + 0.055f) % 1f;
            Invalidate();
        };
        return t;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdatePulseTimer();
    }

    internal void SetState(string text, Color dotColor, Color background, bool pulse = false)
    {
        PulseEnabled = pulse;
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
        using var ring = new Pen(Color.FromArgb(75, accent), 1f);
        using var dot = new SolidBrush(accent);
        e.Graphics.FillPath(bg, path);
        e.Graphics.DrawPath(ring, path);

        var dotSize = ThemePalette.Scale(this, 7);
        var dotX = ThemePalette.Scale(this, 10);
        var dotY = (Height - dotSize) / 2f;

        if (pulseEnabled)
        {
            if (pulseTimer is not { Enabled: true } && Visible && FindForm() is { Visible: true, WindowState: not FormWindowState.Minimized })
            {
                pulseTimer ??= CreatePulseTimer();
                pulseTimer.Start();
            }
            var expand = pulsePhase * ThemePalette.Scale(this, 7);
            var alpha = (int)Math.Round((1f - pulsePhase) * 110);
            if (alpha > 4)
            {
                using var halo = new SolidBrush(Color.FromArgb(alpha, accent));
                e.Graphics.FillEllipse(halo, dotX - expand / 2f, dotY - expand / 2f, dotSize + expand, dotSize + expand);
            }
        }

        e.Graphics.FillEllipse(dot, dotX, dotY, dotSize, dotSize);
        var textX = dotX + dotSize + ThemePalette.Scale(this, 6);
        var textRect = new Rectangle(textX, 0, Math.Max(10, Width - textX - ThemePalette.Scale(this, 8)), Height);
        TextRenderer.DrawText(e.Graphics, label, Font, textRect, accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) pulseTimer?.Dispose();
        base.Dispose(disposing);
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
    private float displayedProgress;
    private float hoverT;
    private readonly object hoverAnimKey = new();
    private readonly object progressAnimKey = new();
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
        var prevProgress = progress;
        progress = progressPercent;
        if (progressPercent is { } target)
        {
            var start = prevProgress.HasValue ? displayedProgress : target;
            if (Math.Abs(start - target) < 0.5f || !Visible)
                displayedProgress = target;
            else
            {
                UiAnimator.Run(progressAnimKey, 260, t =>
                {
                    if (IsDisposed) return;
                    displayedProgress = UiAnimator.Lerp(start, target, t);
                    Invalidate();
                });
            }
        }
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        var start = hoverT;
        UiAnimator.Run(hoverAnimKey, 150, t => { if (!IsDisposed) { hoverT = UiAnimator.Lerp(start, 1f, t); Invalidate(); } });
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        var start = hoverT;
        UiAnimator.Run(hoverAnimKey, 180, t => { if (!IsDisposed) { hoverT = UiAnimator.Lerp(start, 0f, t); Invalidate(); } });
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        var r = ThemePalette.Scale(this, 10);
        using var path = UiDraw.RoundedRect(rect, r);
        var topColor = UiAnimator.LerpColor(palette.SurfaceSheen, palette.SurfaceHover, hoverT * 0.45f);
        using (var fill = new LinearGradientBrush(rect, topColor, palette.Surface, LinearGradientMode.Vertical))
            g.FillPath(fill, path);

        if (palette.Dark && Width > 24)
        {
            using var topSheen = new Pen(Color.FromArgb((int)(20 + 25 * hoverT), Color.White), 1f);
            g.DrawLine(topSheen, r, 1, Width - r, 1);
        }

        var borderColor = UiAnimator.LerpColor(palette.Border, palette.BorderHover, hoverT);
        using var border = new Pen(borderColor, 1f);
        g.DrawPath(border, path);

        var padX = ThemePalette.Scale(this, 13);
        var barW = Math.Max(3, ThemePalette.Scale(this, 3));
        var barPadY = Math.Max(10, Height / 6);
        var barRect = new Rectangle(1, barPadY, barW, Math.Max(12, Height - barPadY * 2));
        using var barPath = UiDraw.RoundedRect(barRect, barW);
        using var barBrush = new LinearGradientBrush(barRect, stripe, Color.FromArgb(165, stripe), LinearGradientMode.Vertical);
        g.FillPath(barBrush, barPath);

        var titleH = Math.Max(14, (int)(Height * 0.22));
        var subH = Math.Max(15, (int)(Height * 0.22));
        var topY = Math.Max(6, Height / 12);

        var titleRect = new Rectangle(padX, topY, Math.Max(20, Width - padX - 8), titleH);
        TextRenderer.DrawText(g, title.ToUpperInvariant(), titleFont, titleRect, palette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (progress is not null)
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
            var fillW = Math.Max(barH, (int)Math.Round(track.Width * Math.Clamp(displayedProgress, 0f, 100f) / 100.0));
            using var fillPath = UiDraw.RoundedRect(new Rectangle(track.X, track.Y, fillW, track.Height), barH / 2);
            using var solidBar = new SolidBrush(stripe);
            g.FillPath(solidBar, fillPath);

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
        if (disposing)
        {
            UiAnimator.Cancel(hoverAnimKey);
            UiAnimator.Cancel(progressAnimKey);
            titleFont.Dispose();
            primaryFont.Dispose();
            secondaryFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class LatencySparkline : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private double?[] samples = [];
    private string lastAdapterName = "";
    private string caption = Strings.T("LATENCY TREND");
    private string stats = Strings.T("Waiting for samples…");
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
        lastAdapterName = adapterName;
        var nextCaption = string.IsNullOrWhiteSpace(adapterName)
            ? Strings.T("LATENCY TREND")
            : Strings.F("LATENCY • {0}", adapterName.ToUpperInvariant());
        var valid = values.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        var nextStats = valid.Length == 0
            ? Strings.T("Waiting for samples…")
            : Strings.F("Min {0} ms  •  Avg {1} ms  •  Max {2} ms", $"{valid.Min():0}", $"{valid.Average():0}", $"{valid.Max():0}");
        if (caption == nextCaption && stats == nextStats && samples.Length == values.Length &&
            samples.SequenceEqual(values)) return;
        caption = nextCaption;
        stats = nextStats;
        samples = values;
        Invalidate();
    }

    internal void RefreshLocalization() => SetSamples(lastAdapterName, samples);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        var r = ThemePalette.Scale(this, 10);
        using var cardPath = UiDraw.RoundedRect(rect, r);
        using (var fill = new LinearGradientBrush(rect, palette.SurfaceSheen, palette.Surface, LinearGradientMode.Vertical))
            g.FillPath(fill, cardPath);
        if (palette.Dark && Width > 24)
        {
            using var topSheen = new Pen(Color.FromArgb(20, Color.White), 1f);
            g.DrawLine(topSheen, r, 1, Width - r, 1);
        }
        using var border = new Pen(palette.Border, 1f);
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
        var pts = points.ToArray();
        using var areaPath = new GraphicsPath();
        if (pts.Length >= 3) areaPath.AddCurve(pts, 0.35f);
        else areaPath.AddLines(pts);
        areaPath.AddLine(pts[^1], new PointF(pts[^1].X, plot.Bottom));
        areaPath.AddLine(new PointF(pts[^1].X, plot.Bottom), new PointF(pts[0].X, plot.Bottom));
        areaPath.CloseFigure();

        var cyanAccent = palette.Dark ? Color.FromArgb(56, 189, 248) : palette.AccentLight;
        using var gradient = new LinearGradientBrush(plot,
            Color.FromArgb(palette.Dark ? 112 : 72, cyanAccent),
            Color.FromArgb(4, palette.Accent), LinearGradientMode.Vertical);
        g.FillPath(gradient, areaPath);

        using var lineGrad = new LinearGradientBrush(plot, cyanAccent, palette.AccentLight, LinearGradientMode.Horizontal);
        using var glowPen = new Pen(Color.FromArgb(54, cyanAccent), 4.8f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var linePen = new Pen(lineGrad, 2.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (pts.Length >= 3)
        {
            g.DrawCurve(glowPen, pts, 0.35f);
            g.DrawCurve(linePen, pts, 0.35f);
        }
        else
        {
            g.DrawLines(glowPen, pts);
            g.DrawLines(linePen, pts);
        }

        var last = pts[^1];
        using var outerHalo = new SolidBrush(Color.FromArgb(48, cyanAccent));
        using var innerHalo = new SolidBrush(Color.FromArgb(120, cyanAccent));
        using var dotBrush = new SolidBrush(Color.White);
        g.FillEllipse(outerHalo, last.X - 7.5f, last.Y - 7.5f, 15f, 15f);
        g.FillEllipse(innerHalo, last.X - 4.5f, last.Y - 4.5f, 9f, 9f);
        g.FillEllipse(dotBrush, last.X - 2.2f, last.Y - 2.2f, 4.4f, 4.4f);

        // Live floating latency pill badge anchored neatly near the latest point
        if (valid.Length > 0 && plot.Width >= ThemePalette.Scale(this, 90))
        {
            var lastVal = valid[^1];
            var pillText = $"{lastVal:0} ms";
            var measured = TextRenderer.MeasureText(pillText, titleFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
            var pillW = measured.Width + ThemePalette.Scale(this, 10);
            var pillH = Math.Max(ThemePalette.Scale(this, 18), measured.Height + 2);
            var pillX = Math.Clamp((int)Math.Round(last.X) - pillW - ThemePalette.Scale(this, 6), plot.Left, Math.Max(plot.Left, plot.Right - pillW));
            var pillY = Math.Clamp((int)Math.Round(last.Y) - pillH - ThemePalette.Scale(this, 6), plot.Top, Math.Max(plot.Top, plot.Bottom - pillH));
            var pillRect = new Rectangle(pillX, pillY, pillW, pillH);
            using var pillPath = UiDraw.RoundedRect(pillRect, pillH / 2);
            using var pillFill = new SolidBrush(Color.FromArgb(palette.Dark ? 225 : 235, palette.SurfaceAlt));
            using var pillBorder = new Pen(Color.FromArgb(145, cyanAccent), 1f);
            g.FillPath(pillFill, pillPath);
            g.DrawPath(pillBorder, pillPath);
            TextRenderer.DrawText(g, pillText, titleFont, pillRect, palette.TextPrimary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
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
    private float hoverT;
    private bool pressed;
    private readonly object animKey = new();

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
        Padding = new(12, 5, 12, 5);
        MinimumSize = new(0, 36);
        Font = new Font("Segoe UI Semibold", 9f);
        DoubleBuffered = true;
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        Padding = new(ThemePalette.Scale(this, 12), ThemePalette.Scale(this, 5), ThemePalette.Scale(this, 12), ThemePalette.Scale(this, 5));
        MinimumSize = new Size(0, ThemePalette.Scale(this, 36));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        var start = hoverT;
        UiAnimator.Run(animKey, 130, t => { if (!IsDisposed) { hoverT = UiAnimator.Lerp(start, 1f, t); Invalidate(); } });
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        pressed = false;
        var start = hoverT;
        UiAnimator.Run(animKey, 160, t => { if (!IsDisposed) { hoverT = UiAnimator.Lerp(start, 0f, t); Invalidate(); } });
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);

        Color bg, fg, border;
        var usePrimaryGradient = false;
        if (!Enabled && variant == ButtonVariant.Success)
        {
            bg = palette.SuccessSoft;
            fg = palette.Success;
            border = Color.FromArgb(145, palette.Success);
        }
        else if (!Enabled && variant == ButtonVariant.Ghost)
        {
            bg = clearBg;
            fg = Color.FromArgb(115, palette.TextMuted);
            border = Color.Transparent;
        }
        else if (!Enabled)
        {
            bg = palette.SurfaceAlt;
            fg = palette.TextMuted;
            border = palette.Border;
        }
        else
        {
            switch (variant)
            {
                case ButtonVariant.Ghost:
                    bg = pressed ? palette.SurfaceAlt : UiAnimator.LerpColor(clearBg, palette.SurfaceHover, hoverT);
                    fg = UiAnimator.LerpColor(palette.TextSecondary, palette.TextPrimary, hoverT);
                    border = hoverT > 0.05f ? Color.FromArgb((int)(hoverT * 140), palette.BorderHover) : Color.Transparent;
                    break;
                case ButtonVariant.Primary:
                    usePrimaryGradient = !pressed;
                    bg = pressed ? palette.AccentHover : UiAnimator.LerpColor(palette.Accent, palette.AccentHover, hoverT);
                    fg = Color.White;
                    border = palette.AccentLight;
                    break;
                case ButtonVariant.Success:
                    bg = palette.SuccessSoft;
                    fg = palette.Success;
                    border = palette.Success;
                    break;
                case ButtonVariant.Danger:
                    bg = UiAnimator.LerpColor(palette.DangerSoft, palette.Danger, hoverT);
                    fg = UiAnimator.LerpColor(palette.Danger, Color.White, hoverT);
                    border = palette.Danger;
                    break;
                default:
                    bg = pressed ? palette.Border : UiAnimator.LerpColor(palette.Surface, palette.SurfaceHover, hoverT);
                    fg = palette.TextPrimary;
                    border = UiAnimator.LerpColor(palette.Border, palette.BorderHover, hoverT);
                    break;
            }
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 8));
        if (usePrimaryGradient)
        {
            var top = UiAnimator.LerpColor(palette.AccentLight, palette.Accent, hoverT * 0.5f);
            using var grad = new LinearGradientBrush(rect, top, bg, LinearGradientMode.Vertical);
            g.FillPath(grad, path);
        }
        else
        {
            using var fill = new SolidBrush(bg);
            g.FillPath(fill, path);
        }

        if (border.A > 0)
        {
            using var pen = new Pen(border, 1f);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, rect, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) UiAnimator.Cancel(animKey);
        base.Dispose(disposing);
    }
}

internal sealed class HeroSummaryCard : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private string activeName = "—";
    private string activeSubtitle = Strings.T("Scanning network interfaces…");
    private string adapterKind = "Ethernet";
    private string healthBadge = "";
    private Color accent = ThemePalette.DarkTheme.Accent;
    private int? score;
    private float displayedScore;
    private (string Label, string Value, string Sub, Color Tint)[] kpis =
    [
        ("LATENCY", "—", "Jitter —", ThemePalette.DarkTheme.Accent),
        ("PROBE LOSS", "—", "HTTPS —", ThemePalette.DarkTheme.Success),
        ("SPEED", "—", "Periodic check", ThemePalette.DarkTheme.Accent),
        ("TRAFFIC", "—", "Session 0 KB", ThemePalette.DarkTheme.Info)
    ];

    private readonly object scoreAnimKey = new();
    private readonly Font nameFont = new("Segoe UI Semibold", 15f);
    private readonly Font subFont = new("Segoe UI", 8.5f);
    private readonly Font scoreNumFont = new("Segoe UI Bold", 13.5f, FontStyle.Bold);
    private readonly Font scoreSubFont = new("Segoe UI Semibold", 7f);
    private readonly Font kpiLabelFont = new("Segoe UI Semibold", 7.5f);
    private readonly Font kpiValFont = new("Segoe UI Semibold", 11.5f);
    private readonly Font kpiSubFont = new("Segoe UI", 8f);

    internal HeroSummaryCard()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Fill;
        Margin = new(0, 0, 10, 0);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Canvas;
        Invalidate();
    }

    internal void SetData(
        string name,
        string subtitle,
        string kind,
        Color statusAccent,
        int? scoreValue,
        (string Label, string Value, string Sub, Color Tint)[] metrics,
        string? healthLabel = null)
    {
        activeName = name;
        activeSubtitle = subtitle;
        adapterKind = kind;
        healthBadge = healthLabel ?? "";
        accent = statusAccent;
        kpis = metrics;

        var prev = score;
        score = scoreValue;
        if (scoreValue is { } target)
        {
            var start = prev.HasValue ? displayedScore : target;
            if (Math.Abs(start - target) < 0.5f || !Visible) displayedScore = target;
            else
            {
                UiAnimator.Run(scoreAnimKey, 260, t =>
                {
                    if (IsDisposed) return;
                    displayedScore = UiAnimator.Lerp(start, target, t);
                    Invalidate();
                });
            }
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        var r = ThemePalette.Scale(this, 12);
        using var cardPath = UiDraw.RoundedRect(rect, r);
        using (var fill = new LinearGradientBrush(rect, palette.SurfaceSheen, palette.Surface, LinearGradientMode.Vertical))
            g.FillPath(fill, cardPath);
        if (palette.Dark && Width > 24)
        {
            using var topSheen = new Pen(Color.FromArgb(20, Color.White), 1f);
            g.DrawLine(topSheen, r, 1, Width - r, 1);
        }
        using (var border = new Pen(palette.Border, 1f))
            g.DrawPath(border, cardPath);

        var padX = ThemePalette.Scale(this, 16);
        var topBandH = ThemePalette.Scale(this, 66);

        // Subtle ambient radial accent wash behind the hero icon tile in Dark mode
        if (palette.Dark && Width > 60)
        {
            using var washPath = new GraphicsPath();
            var washSize = ThemePalette.Scale(this, 150);
            washPath.AddEllipse(-ThemePalette.Scale(this, 24), -ThemePalette.Scale(this, 30), washSize, washSize);
            using var wash = new PathGradientBrush(washPath)
            {
                CenterColor = Color.FromArgb(28, accent),
                SurroundColors = [Color.FromArgb(0, accent)]
            };
            var prevClip = g.Clip;
            g.SetClip(cardPath, CombineMode.Intersect);
            g.FillPath(wash, washPath);
            g.Clip = prevClip;
        }

        // Flagship glowing glass squircle icon tile
        var chipDim = ThemePalette.Scale(this, 46);
        var chipRect = new Rectangle(padX, (topBandH - chipDim) / 2 + ThemePalette.Scale(this, 2), chipDim, chipDim);
        UiDraw.DrawAdapterTile(g, chipRect, adapterKind, accent, palette, hero: true);

        // Right circular Quality Score Gauge Ring
        var ringDim = ThemePalette.Scale(this, 56);
        var scoreRight = Width - padX;
        var ringRect = new Rectangle(scoreRight - ringDim, (topBandH - ringDim) / 2 + ThemePalette.Scale(this, 2), ringDim, ringDim);
        var scoreColor = score is >= 85 ? palette.Success : score is >= 70 ? palette.Accent :
            score is >= 50 ? palette.Warning : score is not null ? palette.Danger : palette.TextMuted;
        var ringStroke = Math.Max(3.5f, ThemePalette.Scale(this, 4));
        var arcInset = (int)Math.Ceiling(ringStroke / 2f) + 1;
        var arcRect = Rectangle.Inflate(ringRect, -arcInset, -arcInset);

        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var trackPen = new Pen(Color.FromArgb(palette.Dark ? 160 : 210, palette.Border), ringStroke))
            g.DrawEllipse(trackPen, arcRect);
        if (score.HasValue)
        {
            var sweep = 360f * Math.Clamp(displayedScore, 0f, 100f) / 100f;
            if (palette.Dark && sweep > 1f)
            {
                using var glowArcPen = new Pen(Color.FromArgb(52, scoreColor), ringStroke * 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(glowArcPen, arcRect, -90f, sweep);
            }
            using var valArcPen = new Pen(scoreColor, ringStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(valArcPen, arcRect, -90f, Math.Max(4f, sweep));
        }

        if (!string.IsNullOrWhiteSpace(healthBadge))
        {
            var numRect = new Rectangle(ringRect.X + 4, ringRect.Y + ThemePalette.Scale(this, 10), ringRect.Width - 8, ThemePalette.Scale(this, 22));
            var capRect = new Rectangle(ringRect.X + 4, numRect.Bottom - ThemePalette.Scale(this, 2), ringRect.Width - 8, ThemePalette.Scale(this, 14));
            TextRenderer.DrawText(g, score is { } s ? s.ToString() : "—", scoreNumFont, numRect, scoreColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, healthBadge, scoreSubFont, capRect, palette.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else
        {
            TextRenderer.DrawText(g, score is { } s ? s.ToString() : "—", scoreNumFont, ringRect, scoreColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // Active Name & Subtitle
        var titleX = chipRect.Right + ThemePalette.Scale(this, 14);
        var titleW = Math.Max(60, ringRect.Left - titleX - ThemePalette.Scale(this, 10));
        var nameRect = new Rectangle(titleX, ThemePalette.Scale(this, 12), titleW, ThemePalette.Scale(this, 26));
        var subRect = new Rectangle(titleX, nameRect.Bottom + ThemePalette.Scale(this, 1), titleW, ThemePalette.Scale(this, 18));
        TextRenderer.DrawText(g, activeName, nameFont, nameRect, palette.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, activeSubtitle, subFont, subRect, palette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Whisper-thin horizontal hairline
        var dividerY = topBandH + ThemePalette.Scale(this, 4);
        using (var line = new Pen(Color.FromArgb(palette.Dark ? 120 : 160, palette.Border), 1f))
            g.DrawLine(line, padX, dividerY, Width - padX, dividerY);

        // Bottom 4 borderless inline KPIs
        if (kpis.Length == 0) return;
        var kpiTop = dividerY + ThemePalette.Scale(this, 7);
        var kpiH = Math.Max(34, Height - kpiTop - ThemePalette.Scale(this, 7));
        var usableW = Math.Max(100, Width - padX * 2);
        var colW = usableW / kpis.Length;
        using var vLine = new Pen(Color.FromArgb(palette.Dark ? 90 : 140, palette.Border), 1f);

        for (var i = 0; i < kpis.Length; i++)
        {
            var x = padX + i * colW;
            var w = i == kpis.Length - 1 ? Width - padX - x : colW;
            if (i > 0) g.DrawLine(vLine, x, kpiTop + 4, x, kpiTop + kpiH - 4);

            var innerX = x + (i == 0 ? 0 : ThemePalette.Scale(this, 12));
            var innerW = Math.Max(30, w - (i == 0 ? 8 : ThemePalette.Scale(this, 18)));
            var lblH = ThemePalette.Scale(this, 14);
            var valH = ThemePalette.Scale(this, 22);
            var item = kpis[i];

            var dotD = Math.Max(5, ThemePalette.Scale(this, 5));
            using (var dotBrush = new SolidBrush(item.Tint))
                g.FillEllipse(dotBrush, innerX, kpiTop + (lblH - dotD) / 2, dotD, dotD);
            var lblOffset = dotD + ThemePalette.Scale(this, 5);
            TextRenderer.DrawText(g, item.Label, kpiLabelFont, new Rectangle(innerX + lblOffset, kpiTop, Math.Max(20, innerW - lblOffset), lblH), palette.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, item.Value, kpiValFont, new Rectangle(innerX, kpiTop + lblH, innerW, valH), palette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, item.Sub, kpiSubFont, new Rectangle(innerX, kpiTop + lblH + valH, innerW, Math.Max(14, kpiH - lblH - valH)), palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiAnimator.Cancel(scoreAnimKey);
            nameFont.Dispose();
            subFont.Dispose();
            scoreNumFont.Dispose();
            scoreSubFont.Dispose();
            kpiLabelFont.Dispose();
            kpiValFont.Dispose();
            kpiSubFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class SegmentedBar : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private string[] items;
    private int selectedIndex;
    private float animatedIndex;
    private int hoveredIndex = -1;
    private readonly object animKey = new();

    internal event EventHandler? SelectedIndexChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            var clamped = items.Length == 0 ? -1 : Math.Clamp(value, 0, items.Length - 1);
            if (selectedIndex == clamped) return;
            var start = animatedIndex;
            selectedIndex = clamped;
            if (!Visible || clamped < 0)
            {
                animatedIndex = Math.Max(0, clamped);
                Invalidate();
            }
            else
            {
                UiAnimator.Run(animKey, 220, t =>
                {
                    if (IsDisposed) return;
                    animatedIndex = UiAnimator.Lerp(start, clamped, t);
                    Invalidate();
                });
            }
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

    internal void SetLabels(params string[] labels)
    {
        if (labels is null || labels.Length == 0) return;
        items = labels;
        if (selectedIndex >= items.Length) selectedIndex = items.Length - 1;
        RecalcSize();
        Invalidate();
    }

    private void RecalcSize()
    {
        var pad = ThemePalette.Scale(this, 30);
        var totalW = ThemePalette.Scale(this, 8);
        foreach (var label in items)
        {
            var sz = TextRenderer.MeasureText(label, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
            totalW += Math.Max(ThemePalette.Scale(this, 80), sz.Width + pad);
        }
        Size = new Size(Math.Max(ThemePalette.Scale(this, 190), totalW), ThemePalette.Scale(this, 36));
    }

    private Rectangle SegmentRect(int index)
    {
        if (items.Length == 0) return Rectangle.Empty;
        var inset = ThemePalette.Scale(this, 3);
        var inner = new Rectangle(inset, inset, Math.Max(1, Width - inset * 2), Math.Max(1, Height - inset * 2));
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
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using var outerPath = UiDraw.RoundedRect(outer, ThemePalette.Scale(this, 8));
        using var bg = new SolidBrush(palette.SurfaceAlt);
        using var border = new Pen(palette.Border, 1f);
        g.FillPath(bg, outerPath);
        g.DrawPath(border, outerPath);

        // Hover pill on inactive segment
        if (hoveredIndex >= 0 && hoveredIndex != selectedIndex && hoveredIndex < items.Length)
        {
            var hoverRect = SegmentRect(hoveredIndex);
            using var hoverPill = UiDraw.RoundedRect(hoverRect, ThemePalette.Scale(this, 6));
            using var hoverBrush = new SolidBrush(palette.SurfaceHover);
            g.FillPath(hoverBrush, hoverPill);
        }

        // Smoothly sliding active pill
        if (items.Length > 0 && selectedIndex >= 0)
        {
            var inset = ThemePalette.Scale(this, 3);
            var inner = new Rectangle(inset, inset, Math.Max(1, Width - inset * 2), Math.Max(1, Height - inset * 2));
            var segW = (float)inner.Width / items.Length;
            var pillX = (int)Math.Round(inner.X + animatedIndex * segW);
            var pillW = (int)Math.Round(segW);
            var pillRect = new Rectangle(pillX, inner.Y, Math.Max(12, pillW), inner.Height);
            using var pillPath = UiDraw.RoundedRect(pillRect, ThemePalette.Scale(this, 6));
            using var pillGrad = new LinearGradientBrush(pillRect, palette.AccentLight, palette.Accent, LinearGradientMode.Vertical);
            g.FillPath(pillGrad, pillPath);
            if (pillRect.Width > 16)
            {
                using var sheen = new Pen(Color.FromArgb(60, Color.White), 1f);
                g.DrawLine(sheen, pillRect.X + 6, pillRect.Y + 1, pillRect.Right - 6, pillRect.Y + 1);
            }
        }

        for (var i = 0; i < items.Length; i++)
        {
            var rect = SegmentRect(i);
            var dist = Math.Clamp(1f - Math.Abs(animatedIndex - i), 0f, 1f);
            var textColor = UiAnimator.LerpColor(palette.TextSecondary, Color.White, dist);
            TextRenderer.DrawText(g, items[i], Font, rect, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) UiAnimator.Cancel(animKey);
        base.Dispose(disposing);
    }
}

internal sealed class ToggleSwitch : CheckBox
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private bool hovered;
    private float thumbPos;
    private readonly object animKey = new();

    internal ToggleSwitch()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Cursor = Cursors.Hand;
        Height = 32;
        Width = 260;
        Font = new Font("Segoe UI", 9.25f);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        ForeColor = theme.TextPrimary;
        Height = Math.Max(ThemePalette.Scale(this, 32), Font.Height + ThemePalette.Scale(this, 10));
        Invalidate();
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        var target = Checked ? 1f : 0f;
        if (!Visible)
        {
            thumbPos = target;
            Invalidate();
        }
        else
        {
            var start = thumbPos;
            UiAnimator.Run(animKey, 180, t =>
            {
                if (IsDisposed) return;
                thumbPos = UiAnimator.Lerp(start, target, t);
                Invalidate();
            });
        }
        base.OnCheckedChanged(e);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? palette.Surface);

        var trackW = ThemePalette.Scale(this, 44);
        var trackH = ThemePalette.Scale(this, 24);
        var trackY = (Height - trackH) / 2;
        var trackRect = new Rectangle(1, trackY, trackW, trackH);
        using var trackPath = UiDraw.RoundedRect(trackRect, trackH / 2);

        var offColor = hovered ? palette.SurfaceHover : palette.SurfaceAlt;
        var onColor = hovered ? palette.AccentHover : palette.Accent;
        var trackColor = UiAnimator.LerpColor(offColor, onColor, thumbPos);
        var borderColor = UiAnimator.LerpColor(palette.BorderHover, palette.AccentLight, thumbPos);
        using var trackBrush = new SolidBrush(trackColor);
        using var trackPen = new Pen(borderColor, 1f);
        g.FillPath(trackBrush, trackPath);
        g.DrawPath(trackPen, trackPath);

        var knobPad = ThemePalette.Scale(this, 3);
        var knobSize = trackH - knobPad * 2;
        var leftX = trackRect.Left + knobPad;
        var rightX = trackRect.Right - knobPad - knobSize;
        var knobX = UiAnimator.Lerp(leftX, rightX, thumbPos);
        var knobColor = UiAnimator.LerpColor(palette.TextSecondary, Color.White, thumbPos);
        using var knobBrush = new SolidBrush(knobColor);
        g.FillEllipse(knobBrush, knobX, trackY + knobPad, knobSize, knobSize);

        var textX = trackRect.Right + ThemePalette.Scale(this, 10);
        var textRect = new Rectangle(textX, 0, Math.Max(20, Width - textX), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? palette.TextPrimary : palette.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) UiAnimator.Cancel(animKey);
        base.Dispose(disposing);
    }
}

internal sealed class FluentTabControl : TabControl
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private readonly Font tabFont = new("Segoe UI Semibold", 9.25f);
    private float indicatorX;
    private float indicatorW;
    private bool indicatorReady;
    private int hoveredTab = -1;
    private readonly object animKey = new();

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
        BackColor = theme.Canvas;
        foreach (TabPage page in TabPages)
        {
            page.BackColor = theme.Canvas;
            page.ForeColor = theme.TextPrimary;
        }
        UpdateTabSizes();
        Invalidate();
    }

    private void UpdateTabSizes()
    {
        var tabH = ThemePalette.Scale(this, 40);
        var maxW = ThemePalette.Scale(this, 176);
        var minW = ThemePalette.Scale(this, 92);
        var tabW = TabCount > 0 && Width > ThemePalette.Scale(this, 80)
            ? Math.Clamp((Width - ThemePalette.Scale(this, 8)) / TabCount, minW, maxW)
            : ThemePalette.Scale(this, 152);
        if (ItemSize.Width != tabW || ItemSize.Height != tabH)
            ItemSize = new Size(tabW, tabH);
        SyncIndicatorImmediate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateTabSizes();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateTabSizes();
    }

    private void SyncIndicatorImmediate()
    {
        if (SelectedIndex >= 0 && SelectedIndex < TabCount && IsHandleCreated)
        {
            var r = GetTabRect(SelectedIndex);
            indicatorX = r.X + 12;
            indicatorW = Math.Max(12, r.Width - 24);
            indicatorReady = true;
        }
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        if (SelectedIndex >= 0 && SelectedIndex < TabCount && IsHandleCreated)
        {
            var r = GetTabRect(SelectedIndex);
            var targetX = r.X + 12f;
            var targetW = Math.Max(12f, r.Width - 24f);
            if (!Visible || !indicatorReady)
            {
                indicatorX = targetX;
                indicatorW = targetW;
                indicatorReady = true;
                Invalidate();
            }
            else
            {
                var startX = indicatorX;
                var startW = indicatorW;
                UiAnimator.Run(animKey, 220, t =>
                {
                    if (IsDisposed) return;
                    indicatorX = UiAnimator.Lerp(startX, targetX, t);
                    indicatorW = UiAnimator.Lerp(startW, targetW, t);
                    Invalidate();
                });
            }
        }
        base.OnSelectedIndexChanged(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = -1;
        for (var i = 0; i < TabCount; i++)
            if (GetTabRect(i).Contains(e.Location)) { hit = i; break; }
        if (hit != hoveredTab) { hoveredTab = hit; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoveredTab != -1) { hoveredTab = -1; Invalidate(); }
        base.OnMouseLeave(e);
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

        if (!indicatorReady) SyncIndicatorImmediate();

        var stripBottom = ItemSize.Height + 2;
        using (var line = new Pen(palette.Border, 1f))
            g.DrawLine(line, 0, stripBottom, Width, stripBottom);

        for (var i = 0; i < TabCount; i++)
        {
            var rect = GetTabRect(i);
            var selected = i == SelectedIndex;
            if (selected || i == hoveredTab)
            {
                var bgRect = new Rectangle(rect.X + 2, rect.Y + 2, Math.Max(10, rect.Width - 4), Math.Max(10, rect.Height - 2));
                using var path = UiDraw.RoundedRect(bgRect, ThemePalette.Scale(this, 6));
                using var fill = new SolidBrush(selected ? palette.Surface : palette.SurfaceAlt);
                g.FillPath(fill, path);
            }

            TextRenderer.DrawText(g, TabPages[i].Text, tabFont, rect,
                selected ? palette.TextPrimary : palette.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        if (indicatorReady && indicatorW > 2)
        {
            var indH = Math.Max(2, ThemePalette.Scale(this, 3));
            var indRect = new Rectangle((int)Math.Round(indicatorX), stripBottom - indH + 1, (int)Math.Round(indicatorW), indH);
            using var indPath = UiDraw.RoundedRect(indRect, indH);
            using var indBrush = new LinearGradientBrush(indRect, palette.Accent, palette.AccentLight, LinearGradientMode.Horizontal);
            g.FillPath(indBrush, indPath);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiAnimator.Cancel(animKey);
            tabFont.Dispose();
        }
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
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Canvas;
        g.Clear(clearBg);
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

internal sealed class FluentStepper : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private decimal minimum;
    private decimal maximum = 100;
    private decimal increment = 1;
    private decimal value;
    private int decimalPlaces;
    private string unitSuffix = "";
    private int hoverZone; // 0=none, 1=minus, 2=plus, 3=center
    private bool pressed;
    private readonly Font valFont = new("Segoe UI Semibold", 9.25f);
    private readonly Font btnFont = new("Segoe UI Semibold", 11f);
    private TextBox? editor;

    internal event EventHandler? ValueChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Minimum
    {
        get => minimum;
        set { minimum = value; if (maximum < minimum) maximum = minimum; if (this.value < minimum) Value = minimum; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Maximum
    {
        get => maximum;
        set { maximum = value; if (minimum > maximum) minimum = maximum; if (this.value > maximum) Value = maximum; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Increment { get => increment; set => increment = value <= 0 ? 1 : value; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int DecimalPlaces { get => decimalPlaces; set { decimalPlaces = Math.Clamp(value, 0, 3); Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string UnitSuffix { get => unitSuffix; set { unitSuffix = value ?? ""; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Value
    {
        get => value;
        set
        {
            var lo = Math.Min(minimum, maximum);
            var hi = Math.Max(minimum, maximum);
            var clamped = Math.Clamp(Math.Round(value, decimalPlaces), lo, hi);
            if (this.value == clamped) return;
            this.value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal FluentStepper()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Size = new Size(138, 32);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        Height = ThemePalette.Scale(this, 32);
        Invalidate();
    }

    private Rectangle MinusRect => new(2, 2, ThemePalette.Scale(this, 30), Math.Max(10, Height - 5));
    private Rectangle PlusRect => new(Width - ThemePalette.Scale(this, 30) - 2, 2, ThemePalette.Scale(this, 30), Math.Max(10, Height - 5));
    private Rectangle CenterRect => new(MinusRect.Right + 2, 2, Math.Max(24, PlusRect.Left - MinusRect.Right - 4), Math.Max(10, Height - 5));

    private void StepBy(int direction)
    {
        if (!Enabled) return;
        Value = Math.Clamp(value + increment * direction, minimum, maximum);
    }

    private void BeginInlineEdit()
    {
        if (!Enabled || editor is not null) return;
        var box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            TextAlign = HorizontalAlignment.Center,
            Font = valFont,
            BackColor = palette.SurfaceAlt,
            ForeColor = palette.TextPrimary,
            Text = value.ToString(decimalPlaces > 0 ? $"F{decimalPlaces}" : "0", System.Globalization.CultureInfo.InvariantCulture)
        };
        var cr = CenterRect;
        box.Bounds = new Rectangle(cr.X + 2, (Height - box.PreferredHeight) / 2, Math.Max(20, cr.Width - 4), box.PreferredHeight);
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitInlineEdit(save: true); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CommitInlineEdit(save: false); }
        };
        box.LostFocus += (_, _) => CommitInlineEdit(save: true);
        editor = box;
        Controls.Add(box);
        box.Focus();
        box.SelectAll();
    }

    private void CommitInlineEdit(bool save)
    {
        if (editor is null) return;
        var box = editor;
        editor = null;
        if (save && decimal.TryParse(box.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            Value = parsed;
        Controls.Remove(box);
        box.Dispose();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var zone = MinusRect.Contains(e.Location) ? 1 : PlusRect.Contains(e.Location) ? 2 : CenterRect.Contains(e.Location) ? 3 : 0;
        if (zone != hoverZone) { hoverZone = zone; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoverZone != 0 || pressed) { hoverZone = 0; pressed = false; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button == MouseButtons.Left)
        {
            pressed = true;
            if (MinusRect.Contains(e.Location)) StepBy(-1);
            else if (PlusRect.Contains(e.Location)) StepBy(1);
            else if (CenterRect.Contains(e.Location)) BeginInlineEdit();
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (pressed) { pressed = false; Invalidate(); }
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Enabled && e.Delta != 0) StepBy(e.Delta > 0 ? 1 : -1);
        base.OnMouseWheel(e);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Up or Keys.Right) { StepBy(1); e.Handled = true; }
        else if (e.KeyCode is Keys.Down or Keys.Left) { StepBy(-1); e.Handled = true; }
        else if (e.KeyCode == Keys.Enter) { BeginInlineEdit(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Surface;
        g.Clear(clearBg);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        var r = ThemePalette.Scale(this, 8);
        using var pill = UiDraw.RoundedRect(rect, r);
        using (var bg = new SolidBrush(Enabled ? palette.SurfaceAlt : palette.Surface))
            g.FillPath(bg, pill);

        // Hover pill on minus/plus buttons
        if (Enabled && hoverZone is 1 or 2)
        {
            var zr = hoverZone == 1 ? MinusRect : PlusRect;
            using var zp = UiDraw.RoundedRect(zr, ThemePalette.Scale(this, 6));
            using var zb = new SolidBrush(pressed ? palette.AccentSoft : palette.SurfaceHover);
            g.FillPath(zb, zp);
        }

        // Subtle bottom progress range indicator
        if (maximum > minimum)
        {
            var ratio = (double)(value - minimum) / (double)(maximum - minimum);
            var trackW = Math.Max(10, Width - r * 2);
            var fillW = Math.Clamp((int)Math.Round(trackW * ratio), 0, trackW);
            if (fillW > 0)
            {
                using var prog = new SolidBrush(Enabled ? Color.FromArgb(170, palette.Accent) : palette.Border);
                g.FillRectangle(prog, r, Height - 3, fillW, 2);
            }
        }

        var borderColor = hoverZone != 0 && Enabled ? palette.BorderHover : palette.Border;
        using (var pen = new Pen(borderColor, 1f))
            g.DrawPath(pen, pill);

        var btnFg = Enabled ? palette.TextSecondary : palette.TextMuted;
        TextRenderer.DrawText(g, "−", btnFont, MinusRect, hoverZone == 1 && Enabled ? palette.AccentLight : btnFg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, "+", btnFont, PlusRect, hoverZone == 2 && Enabled ? palette.AccentLight : btnFg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        if (editor is null)
        {
            var formatted = value.ToString(decimalPlaces > 0 ? $"F{decimalPlaces}" : "0", System.Globalization.CultureInfo.InvariantCulture);
            var display = string.IsNullOrEmpty(unitSuffix) ? formatted : $"{formatted} {unitSuffix}";
            TextRenderer.DrawText(g, display, valFont, CenterRect, Enabled ? palette.TextPrimary : palette.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            valFont.Dispose();
            btnFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class UptimeTimelineBar : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private UptimeState[] states = [];

    internal UptimeTimelineBar()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 20;
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        Invalidate();
    }

    internal void SetStates(UptimeState[] timeline)
    {
        states = timeline ?? [];
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Surface;
        g.Clear(clearBg);

        var count = states.Length == 0 ? 48 : states.Length;
        var gap = 2f;
        var segW = Math.Max(2f, (Width - gap * (count - 1)) / count);
        var segH = Math.Max(8, Height - 4);
        for (var i = 0; i < count; i++)
        {
            var st = i < states.Length ? states[i] : UptimeState.Unknown;
            var color = st switch
            {
                UptimeState.Healthy => palette.Success,
                UptimeState.Degraded => palette.Warning,
                UptimeState.Offline => palette.Danger,
                _ => palette.Border
            };
            var x = (int)Math.Round(i * (segW + gap));
            var w = Math.Max(2, (int)Math.Floor(segW));
            using var path = UiDraw.RoundedRect(new Rectangle(x, 2, w, segH), Math.Min(3, w / 2));
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
        }
    }
}

internal sealed class FluentSlider : Control
{
    private ThemePalette palette = ThemePalette.DarkTheme;
    private int minimum;
    private int maximum = 100;
    private int step = 1;
    private int value = 70;
    private string unitSuffix = "%";
    private bool hovered;
    private bool dragging;
    private readonly Font valFont = new("Segoe UI Semibold", 8.75f);

    internal event EventHandler? ValueChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Minimum
    {
        get => minimum;
        set { minimum = value; if (maximum < minimum) maximum = minimum; if (this.value < minimum) Value = minimum; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Maximum
    {
        get => maximum;
        set { maximum = value; if (minimum > maximum) minimum = maximum; if (this.value > maximum) Value = maximum; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Step { get => step; set => step = Math.Max(1, value); }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string UnitSuffix { get => unitSuffix; set { unitSuffix = value ?? ""; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => value;
        set
        {
            var lo = Math.Min(minimum, maximum);
            var hi = Math.Max(minimum, maximum);
            var clamped = Math.Clamp(value, lo, hi);
            if (this.value == clamped) return;
            this.value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal FluentSlider()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Size = new Size(176, 30);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        Height = ThemePalette.Scale(this, 30);
        Invalidate();
    }

    private Rectangle TrackBounds
    {
        get
        {
            var labelW = ThemePalette.Scale(this, 44);
            var padX = ThemePalette.Scale(this, 9);
            var trackH = Math.Max(4, ThemePalette.Scale(this, 5));
            var trackW = Math.Max(36, Width - labelW - padX * 2);
            return new Rectangle(padX, (Height - trackH) / 2, trackW, trackH);
        }
    }

    private void SetFromX(int mouseX)
    {
        if (!Enabled || maximum <= minimum) return;
        var track = TrackBounds;
        var ratio = Math.Clamp((double)(mouseX - track.Left) / Math.Max(1, track.Width), 0.0, 1.0);
        var raw = minimum + ratio * (maximum - minimum);
        var snapped = (int)Math.Round((raw - minimum) / step) * step + minimum;
        Value = Math.Clamp(snapped, minimum, maximum);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button == MouseButtons.Left && Enabled)
        {
            dragging = true;
            SetFromX(e.X);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging && Enabled) SetFromX(e.X);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging) { dragging = false; Invalidate(); }
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Enabled && e.Delta != 0)
            Value = Math.Clamp(value + (e.Delta > 0 ? step : -step), minimum, maximum);
        base.OnMouseWheel(e);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) { base.OnKeyDown(e); return; }
        if (e.KeyCode is Keys.Right or Keys.Up) { Value = Math.Clamp(value + step, minimum, maximum); e.Handled = true; }
        else if (e.KeyCode is Keys.Left or Keys.Down) { Value = Math.Clamp(value - step, minimum, maximum); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clearBg = Parent is { BackColor.A: 255 } p ? p.BackColor : palette.Surface;
        g.Clear(clearBg);

        var track = TrackBounds;
        using (var tp = UiDraw.RoundedRect(track, track.Height / 2))
        using (var tb = new SolidBrush(palette.Border))
            g.FillPath(tb, tp);

        var ratio = maximum > minimum ? Math.Clamp((double)(value - minimum) / (maximum - minimum), 0.0, 1.0) : 0.0;
        var fillW = (int)Math.Round(track.Width * ratio);
        if (fillW > 0)
        {
            var fillRect = new Rectangle(track.X, track.Y, Math.Max(track.Height, fillW), track.Height);
            using var fp = UiDraw.RoundedRect(fillRect, track.Height / 2);
            using var fb = new SolidBrush(Enabled ? palette.Accent : palette.TextMuted);
            g.FillPath(fb, fp);
        }

        var thumbDim = ThemePalette.Scale(this, dragging ? 15 : 13);
        var thumbCx = track.Left + (int)Math.Round(track.Width * ratio);
        var thumbCy = track.Top + track.Height / 2;
        if (Enabled && (hovered || dragging))
        {
            var haloDim = thumbDim + ThemePalette.Scale(this, 8);
            using var halo = new SolidBrush(Color.FromArgb(65, palette.AccentLight));
            g.FillEllipse(halo, thumbCx - haloDim / 2, thumbCy - haloDim / 2, haloDim, haloDim);
        }
        using (var thumbBrush = new SolidBrush(Enabled ? Color.White : palette.SurfaceAlt))
        using (var thumbPen = new Pen(Enabled ? palette.Accent : palette.Border, 2f))
        {
            var tr = new Rectangle(thumbCx - thumbDim / 2, thumbCy - thumbDim / 2, thumbDim, thumbDim);
            g.FillEllipse(thumbBrush, tr);
            g.DrawEllipse(thumbPen, tr);
        }

        var valRect = new Rectangle(track.Right + ThemePalette.Scale(this, 8), 0, Math.Max(30, Width - track.Right - ThemePalette.Scale(this, 10)), Height);
        TextRenderer.DrawText(g, $"{value}{unitSuffix}", valFont, valRect, Enabled ? palette.TextPrimary : palette.TextMuted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) valFont.Dispose();
        base.Dispose(disposing);
    }
}
