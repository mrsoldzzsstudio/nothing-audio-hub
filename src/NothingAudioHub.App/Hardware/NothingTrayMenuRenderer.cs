using System.Drawing;
using System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Custom WinForms ToolStrip renderer that styles the system tray ContextMenuStrip
/// (and its nested submenus) to match NOTHING AUDIO HUB's Carbon Dark and Paper Light themes.
/// </summary>
public sealed class NothingTrayMenuRenderer : Forms.ToolStripProfessionalRenderer
{
    private readonly NothingTrayPalette _palette;

    public NothingTrayMenuRenderer(bool isDark)
        : base(new NothingTrayColorTable(NothingTrayPalette.ForTheme(isDark)))
    {
        _palette = NothingTrayPalette.ForTheme(isDark);
        RoundedEdges = false;
    }

    public static void ApplyToMenu(Forms.ContextMenuStrip menu, bool isDark, Font font)
    {
        var palette = NothingTrayPalette.ForTheme(isDark);
        var renderer = new NothingTrayMenuRenderer(isDark);

        ApplyToDropDown(menu, renderer, palette, font);
    }

    private static void ApplyToDropDown(
        Forms.ToolStripDropDown dropDown,
        NothingTrayMenuRenderer renderer,
        NothingTrayPalette palette,
        Font font)
    {
        dropDown.Renderer = renderer;
        dropDown.BackColor = palette.Background;
        dropDown.ForeColor = palette.PrimaryText;
        dropDown.Font = font;
        dropDown.Padding = new Forms.Padding(4, 5, 4, 5);
        if (dropDown is Forms.ToolStripDropDownMenu dropDownMenu)
        {
            dropDownMenu.ShowImageMargin = false;
            dropDownMenu.ShowCheckMargin = true;
        }

        foreach (Forms.ToolStripItem item in dropDown.Items)
        {
            item.ForeColor = item.Enabled ? palette.PrimaryText : palette.DisabledText;
            item.BackColor = palette.Background;
            item.Font = font;

            if (item is Forms.ToolStripMenuItem menuItem)
            {
                menuItem.Padding = new Forms.Padding(4, 4, 8, 4);
                if (menuItem.HasDropDownItems && menuItem.DropDown is Forms.ToolStripDropDown childDropDown)
                {
                    ApplyToDropDown(childDropDown, renderer, palette, font);
                }
            }
        }
    }

    protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
    {
        using var bg = new SolidBrush(_palette.Background);
        e.Graphics.FillRectangle(bg, e.AffectedBounds);
    }

    protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e)
    {
        using var bg = new SolidBrush(_palette.Background);
        e.Graphics.FillRectangle(bg, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
    {
        var rect = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        using var pen = new Pen(_palette.Border, 1f);
        e.Graphics.DrawRectangle(pen, rect);
    }

    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        var rect = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
        if (e.Item.Selected && e.Item.Enabled)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var hoverBrush = new SolidBrush(_palette.HoverFill);
            using var hoverBorder = new Pen(_palette.HoverBorder, 1f);
            using var path = CreateRoundedRect(rect, 5f);
            e.Graphics.FillPath(hoverBrush, path);
            e.Graphics.DrawPath(hoverBorder, path);

            // Subtle Nothing Red active hover bar on the left edge
            using var redBrush = new SolidBrush(_palette.AccentRed);
            e.Graphics.FillRectangle(redBrush, rect.X + 1, rect.Y + 4, 2.5f, Math.Max(4, rect.Height - 8));
        }
        else
        {
            using var bg = new SolidBrush(_palette.Background);
            e.Graphics.FillRectangle(bg, new Rectangle(Point.Empty, e.Item.Size));
        }
    }

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _palette.PrimaryText : _palette.DisabledText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(_palette.Separator, 1f);
        e.Graphics.DrawLine(pen, 10, y, Math.Max(10, e.Item.Width - 10), y);
    }

    protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
    {
        bool enabled = e.Item?.Enabled ?? true;
        bool selected = e.Item?.Selected ?? false;
        e.ArrowColor = !enabled
            ? _palette.DisabledText
            : (selected ? _palette.PrimaryText : _palette.SecondaryText);
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        // Minimalist Nothing Red indicator dot instead of standard Win32 checkmark box
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = e.ImageRectangle;
        float dotSize = 5.5f;
        float x = bounds.X + (bounds.Width - dotSize) / 2f;
        float y = bounds.Y + (bounds.Height - dotSize) / 2f;
        using var redBrush = new SolidBrush(_palette.AccentRed);
        e.Graphics.FillEllipse(redBrush, x, y, dotSize, dotSize);
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed record NothingTrayPalette(
        Color Background,
        Color Border,
        Color HoverFill,
        Color HoverBorder,
        Color Separator,
        Color PrimaryText,
        Color SecondaryText,
        Color DisabledText,
        Color AccentRed)
    {
        public static NothingTrayPalette ForTheme(bool isDark) => isDark
            ? new NothingTrayPalette(
                Background: Color.FromArgb(0x14, 0x14, 0x18),
                Border: Color.FromArgb(0x2F, 0x2F, 0x38),
                HoverFill: Color.FromArgb(0x20, 0x20, 0x28),
                HoverBorder: Color.FromArgb(0x3A, 0x3A, 0x45),
                Separator: Color.FromArgb(0x26, 0x26, 0x2C),
                PrimaryText: Color.FromArgb(0xF2, 0xF2, 0xF2),
                SecondaryText: Color.FromArgb(0x96, 0x96, 0xA2),
                DisabledText: Color.FromArgb(0x64, 0x64, 0x70),
                AccentRed: Color.FromArgb(0xD7, 0x19, 0x21))
            : new NothingTrayPalette(
                Background: Color.FromArgb(0xFF, 0xFF, 0xFF),
                Border: Color.FromArgb(0x8E, 0x8E, 0x86),
                HoverFill: Color.FromArgb(0xE8, 0xE8, 0xE1),
                HoverBorder: Color.FromArgb(0xB6, 0xB6, 0xAE),
                Separator: Color.FromArgb(0xD4, 0xD4, 0xCC),
                PrimaryText: Color.FromArgb(0x11, 0x11, 0x14),
                SecondaryText: Color.FromArgb(0x46, 0x46, 0x50),
                DisabledText: Color.FromArgb(0x76, 0x76, 0x80),
                AccentRed: Color.FromArgb(0xD7, 0x19, 0x21));
    }

    private sealed class NothingTrayColorTable : Forms.ProfessionalColorTable
    {
        private readonly NothingTrayPalette _p;

        public NothingTrayColorTable(NothingTrayPalette palette)
        {
            _p = palette;
            UseSystemColors = false;
        }

        public override Color ToolStripDropDownBackground => _p.Background;
        public override Color MenuBorder => _p.Border;
        public override Color MenuItemBorder => _p.HoverBorder;
        public override Color MenuItemSelected => _p.HoverFill;
        public override Color MenuItemSelectedGradientBegin => _p.HoverFill;
        public override Color MenuItemSelectedGradientEnd => _p.HoverFill;
        public override Color ImageMarginGradientBegin => _p.Background;
        public override Color ImageMarginGradientMiddle => _p.Background;
        public override Color ImageMarginGradientEnd => _p.Background;
        public override Color SeparatorDark => _p.Separator;
        public override Color SeparatorLight => _p.Separator;
    }
}
