using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NetSwitch;

internal sealed record ThemePalette(
    bool Dark,
    Color Canvas,
    Color Surface,
    Color SurfaceSheen,
    Color SurfaceAlt,
    Color SurfaceHover,
    Color Border,
    Color BorderHover,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color Accent,
    Color AccentLight,
    Color AccentHover,
    Color AccentSoft,
    Color Success,
    Color SuccessSoft,
    Color Warning,
    Color WarningSoft,
    Color Danger,
    Color DangerSoft,
    Color Info,
    Color InfoSoft,
    Color SelectionBack,
    Color GridHeaderBack,
    Color BannerInfoBg,
    Color BannerWarnBg,
    Color BannerDangerBg)
{
    internal static ThemePalette DarkTheme { get; } = new(
        Dark: true,
        Canvas: Color.FromArgb(12, 17, 28),
        Surface: Color.FromArgb(18, 25, 39),
        SurfaceSheen: Color.FromArgb(21, 29, 46),
        SurfaceAlt: Color.FromArgb(24, 33, 52),
        SurfaceHover: Color.FromArgb(30, 41, 64),
        Border: Color.FromArgb(30, 41, 61),
        BorderHover: Color.FromArgb(51, 71, 105),
        TextPrimary: Color.FromArgb(244, 247, 251),
        TextSecondary: Color.FromArgb(139, 155, 180),
        TextMuted: Color.FromArgb(94, 109, 134),
        Accent: Color.FromArgb(59, 130, 246),
        AccentLight: Color.FromArgb(96, 165, 250),
        AccentHover: Color.FromArgb(37, 99, 235),
        AccentSoft: Color.FromArgb(24, 42, 74),
        Success: Color.FromArgb(16, 185, 129),
        SuccessSoft: Color.FromArgb(14, 48, 41),
        Warning: Color.FromArgb(245, 158, 11),
        WarningSoft: Color.FromArgb(54, 39, 16),
        Danger: Color.FromArgb(244, 63, 94),
        DangerSoft: Color.FromArgb(58, 22, 33),
        Info: Color.FromArgb(139, 92, 246),
        InfoSoft: Color.FromArgb(38, 28, 68),
        SelectionBack: Color.FromArgb(25, 43, 74),
        GridHeaderBack: Color.FromArgb(16, 22, 35),
        BannerInfoBg: Color.FromArgb(19, 34, 60),
        BannerWarnBg: Color.FromArgb(46, 34, 16),
        BannerDangerBg: Color.FromArgb(52, 20, 30));

    internal static ThemePalette LightTheme { get; } = new(
        Dark: false,
        Canvas: Color.FromArgb(246, 248, 252),
        Surface: Color.FromArgb(255, 255, 255),
        SurfaceSheen: Color.FromArgb(253, 254, 255),
        SurfaceAlt: Color.FromArgb(248, 250, 253),
        SurfaceHover: Color.FromArgb(238, 243, 251),
        Border: Color.FromArgb(229, 236, 246),
        BorderHover: Color.FromArgb(203, 215, 234),
        TextPrimary: Color.FromArgb(15, 23, 42),
        TextSecondary: Color.FromArgb(100, 116, 139),
        TextMuted: Color.FromArgb(148, 163, 184),
        Accent: Color.FromArgb(37, 99, 235),
        AccentLight: Color.FromArgb(59, 130, 246),
        AccentHover: Color.FromArgb(29, 78, 216),
        AccentSoft: Color.FromArgb(224, 237, 255),
        Success: Color.FromArgb(5, 150, 105),
        SuccessSoft: Color.FromArgb(215, 250, 233),
        Warning: Color.FromArgb(217, 119, 6),
        WarningSoft: Color.FromArgb(254, 244, 206),
        Danger: Color.FromArgb(225, 29, 72),
        DangerSoft: Color.FromArgb(255, 231, 234),
        Info: Color.FromArgb(124, 58, 237),
        InfoSoft: Color.FromArgb(240, 236, 255),
        SelectionBack: Color.FromArgb(228, 240, 255),
        GridHeaderBack: Color.FromArgb(249, 250, 253),
        BannerInfoBg: Color.FromArgb(234, 243, 255),
        BannerWarnBg: Color.FromArgb(255, 248, 228),
        BannerDangerBg: Color.FromArgb(255, 236, 239));

    internal static ThemePalette For(bool dark) => dark ? DarkTheme : LightTheme;

    internal static int Scale(Control control, int logicalPx) =>
        (int)Math.Round(logicalPx * Math.Max(96, control.DeviceDpi) / 96.0);

    internal static void FitToScreen(Form form, int desiredWidth, int desiredHeight, int minWidth, int minHeight)
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var scale = Math.Max(1.0, form.DeviceDpi / 96.0);
        var w = Math.Min((int)Math.Round(desiredWidth * scale), Math.Max(480, area.Width - 36));
        var h = Math.Min((int)Math.Round(desiredHeight * scale), Math.Max(400, area.Height - 36));
        var minW = Math.Min((int)Math.Round(minWidth * scale), w);
        var minH = Math.Min((int)Math.Round(minHeight * scale), h);
        form.MinimumSize = new Size(minW, minH);
        form.ClientSize = new Size(Math.Max(minW, w), Math.Max(minH, h));
    }

    internal static Rectangle ClampToScreen(Rectangle bounds)
    {
        var area = Screen.FromRectangle(bounds).WorkingArea;
        var w = Math.Min(bounds.Width, area.Width);
        var h = Math.Min(bounds.Height, area.Height);
        var x = Math.Clamp(bounds.X, area.Left, Math.Max(area.Left, area.Right - w));
        var y = Math.Clamp(bounds.Y, area.Top, Math.Max(area.Top, area.Bottom - h));
        return new Rectangle(x, y, w, h);
    }

    internal static void ApplyTitleBar(Form form, bool dark)
    {
        if (!form.IsHandleCreated) return;
        var value = dark ? 1 : 0;
        const int DwmwaUseImmersiveDarkMode = 20;
        const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        if (DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
            DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkModeBefore20H1, ref value, sizeof(int));
        ApplyRoundedCorners(form.Handle);
    }

    internal static void ApplyRoundedCorners(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        const int DwmwaWindowCornerPreference = 33;
        var preference = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    private static readonly Font MenuFont = new("Segoe UI", 9.25f);
    private static readonly EventHandler PopupHandleCreated = (sender, _) =>
    {
        if (sender is Control control && control.IsHandleCreated)
            ApplyRoundedCorners(control.Handle);
    };

    internal static void StyleMenu(ContextMenuStrip menu, ThemePalette palette)
    {
        menu.BackColor = palette.Surface;
        menu.ForeColor = palette.TextPrimary;
        menu.Padding = new Padding(4, 6, 4, 6);
        if (!ReferenceEquals(menu.Font, MenuFont)) menu.Font = MenuFont;
        menu.Renderer = new ThemedToolStripRenderer(palette);
        if (menu.IsHandleCreated) ApplyRoundedCorners(menu.Handle);
        else
        {
            menu.HandleCreated -= PopupHandleCreated;
            menu.HandleCreated += PopupHandleCreated;
        }
        StyleItems(menu.Items, palette);
    }

    internal static void StyleItems(ToolStripItemCollection items, ThemePalette palette)
    {
        foreach (ToolStripItem item in items)
        {
            item.ForeColor = item.Enabled ? palette.TextPrimary : palette.TextMuted;
            item.BackColor = palette.Surface;
            if (item is ToolStripMenuItem menuItem)
            {
                menuItem.Padding = new Padding(4, 4, 8, 4);
                if (menuItem.HasDropDownItems)
                {
                    if (menuItem.DropDown is ToolStripDropDownMenu dd)
                    {
                        dd.BackColor = palette.Surface;
                        dd.Padding = new Padding(4, 6, 4, 6);
                        if (dd.IsHandleCreated) ApplyRoundedCorners(dd.Handle);
                        else
                        {
                            dd.HandleCreated -= PopupHandleCreated;
                            dd.HandleCreated += PopupHandleCreated;
                        }
                    }
                    StyleItems(menuItem.DropDownItems, palette);
                }
            }
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal sealed class ThemedToolStripRenderer(ThemePalette palette)
    : ToolStripProfessionalRenderer(new PaletteColorTable(palette))
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var bg = new SolidBrush(palette.Surface);
        e.Graphics.FillRectangle(bg, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(palette.BorderHover, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var rect = new Rectangle(4, 1, Math.Max(1, e.Item.Width - 8), Math.Max(1, e.Item.Height - 2));
        if (e.Item.Selected && e.Item.Enabled)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = UiDraw.RoundedRect(rect, 6);
            using var fill = new SolidBrush(palette.SurfaceHover);
            e.Graphics.FillPath(fill, path);
        }
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(e.ImageRectangle.X + 2, e.ImageRectangle.Y + 2, 16, 16);
        using var path = UiDraw.RoundedRect(r, 4);
        using var fill = new SolidBrush(palette.AccentSoft);
        using var pen = new Pen(palette.Accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawLines(pen, [new Point(r.X + 4, r.Y + 8), new Point(r.X + 7, r.Y + 11), new Point(r.X + 12, r.Y + 5)]);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Enabled == true ? palette.TextSecondary : palette.TextMuted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? palette.TextPrimary : palette.TextMuted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(palette.Border);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    private sealed class PaletteColorTable(ThemePalette palette) : ProfessionalColorTable
    {
        public override Color MenuItemSelected => palette.SurfaceHover;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color ToolStripDropDownBackground => palette.Surface;
        public override Color ImageMarginGradientBegin => palette.Surface;
        public override Color ImageMarginGradientMiddle => palette.Surface;
        public override Color ImageMarginGradientEnd => palette.Surface;
        public override Color MenuBorder => palette.BorderHover;
    }
}
