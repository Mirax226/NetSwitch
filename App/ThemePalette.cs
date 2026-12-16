using System.Runtime.InteropServices;

namespace NetSwitch;

internal sealed record ThemePalette(
    bool Dark,
    Color Canvas,
    Color Surface,
    Color SurfaceAlt,
    Color SurfaceHover,
    Color Border,
    Color BorderHover,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color Accent,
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
        Canvas: Color.FromArgb(14, 19, 30),
        Surface: Color.FromArgb(23, 30, 45),
        SurfaceAlt: Color.FromArgb(30, 39, 57),
        SurfaceHover: Color.FromArgb(37, 48, 70),
        Border: Color.FromArgb(45, 58, 82),
        BorderHover: Color.FromArgb(72, 92, 128),
        TextPrimary: Color.FromArgb(241, 245, 249),
        TextSecondary: Color.FromArgb(148, 163, 184),
        TextMuted: Color.FromArgb(100, 116, 139),
        Accent: Color.FromArgb(59, 130, 246),
        AccentHover: Color.FromArgb(37, 99, 235),
        AccentSoft: Color.FromArgb(28, 48, 84),
        Success: Color.FromArgb(16, 185, 129),
        SuccessSoft: Color.FromArgb(15, 54, 46),
        Warning: Color.FromArgb(245, 158, 11),
        WarningSoft: Color.FromArgb(62, 44, 18),
        Danger: Color.FromArgb(239, 68, 68),
        DangerSoft: Color.FromArgb(66, 26, 34),
        Info: Color.FromArgb(139, 92, 246),
        InfoSoft: Color.FromArgb(44, 32, 76),
        SelectionBack: Color.FromArgb(31, 52, 86),
        GridHeaderBack: Color.FromArgb(19, 26, 39),
        BannerInfoBg: Color.FromArgb(22, 38, 66),
        BannerWarnBg: Color.FromArgb(52, 38, 18),
        BannerDangerBg: Color.FromArgb(56, 23, 30));

    internal static ThemePalette LightTheme { get; } = new(
        Dark: false,
        Canvas: Color.FromArgb(243, 246, 251),
        Surface: Color.FromArgb(255, 255, 255),
        SurfaceAlt: Color.FromArgb(247, 250, 253),
        SurfaceHover: Color.FromArgb(236, 242, 250),
        Border: Color.FromArgb(222, 230, 241),
        BorderHover: Color.FromArgb(186, 200, 220),
        TextPrimary: Color.FromArgb(15, 23, 42),
        TextSecondary: Color.FromArgb(71, 85, 105),
        TextMuted: Color.FromArgb(148, 163, 184),
        Accent: Color.FromArgb(37, 99, 235),
        AccentHover: Color.FromArgb(29, 78, 216),
        AccentSoft: Color.FromArgb(219, 234, 254),
        Success: Color.FromArgb(5, 150, 105),
        SuccessSoft: Color.FromArgb(209, 250, 229),
        Warning: Color.FromArgb(217, 119, 6),
        WarningSoft: Color.FromArgb(254, 243, 199),
        Danger: Color.FromArgb(220, 38, 38),
        DangerSoft: Color.FromArgb(254, 226, 226),
        Info: Color.FromArgb(124, 58, 237),
        InfoSoft: Color.FromArgb(237, 233, 254),
        SelectionBack: Color.FromArgb(224, 237, 255),
        GridHeaderBack: Color.FromArgb(241, 245, 249),
        BannerInfoBg: Color.FromArgb(232, 242, 255),
        BannerWarnBg: Color.FromArgb(255, 247, 224),
        BannerDangerBg: Color.FromArgb(254, 234, 234));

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
    }

    internal static void StyleMenu(ContextMenuStrip menu, ThemePalette palette)
    {
        menu.BackColor = palette.Surface;
        menu.ForeColor = palette.TextPrimary;
        menu.Renderer = new ThemedToolStripRenderer(palette);
        StyleItems(menu.Items, palette);
    }

    internal static void StyleItems(ToolStripItemCollection items, ThemePalette palette)
    {
        foreach (ToolStripItem item in items)
        {
            item.ForeColor = item.Enabled ? palette.TextPrimary : palette.TextMuted;
            item.BackColor = palette.Surface;
            if (item is ToolStripMenuItem menuItem && menuItem.HasDropDownItems)
                StyleItems(menuItem.DropDownItems, palette);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal sealed class ThemedToolStripRenderer(ThemePalette palette)
    : ToolStripProfessionalRenderer(new PaletteColorTable(palette))
{
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? palette.TextPrimary : palette.TextMuted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(palette.Border);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    private sealed class PaletteColorTable(ThemePalette palette) : ProfessionalColorTable
    {
        public override Color MenuItemSelected => palette.SurfaceHover;
        public override Color MenuItemBorder => palette.Border;
        public override Color ToolStripDropDownBackground => palette.Surface;
        public override Color ImageMarginGradientBegin => palette.Surface;
        public override Color ImageMarginGradientMiddle => palette.Surface;
        public override Color ImageMarginGradientEnd => palette.Surface;
        public override Color MenuBorder => palette.Border;
        public override Color CheckBackground => palette.AccentSoft;
        public override Color CheckSelectedBackground => palette.AccentSoft;
        public override Color CheckPressedBackground => palette.AccentSoft;
    }
}
