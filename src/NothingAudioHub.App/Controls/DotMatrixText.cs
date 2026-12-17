using System.Windows;
using System.Windows.Media;

namespace NothingAudioHub.App.Controls;

/// <summary>
/// Crisp custom vector dot-matrix text renderer inspired by Nothing OS NDot typography.
/// Renders uppercase text, digits, and punctuation on an exact 5x7 circular dot grid
/// with zero reliance on external font installation.
/// </summary>
public sealed class DotMatrixText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DotSizeProperty =
        DependencyProperty.Register(nameof(DotSize), typeof(double), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(2.2, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DotSpacingProperty =
        DependencyProperty.Register(nameof(DotSpacing), typeof(double), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(1.1, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CharSpacingProperty =
        DependencyProperty.Register(nameof(CharSpacing), typeof(double), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty =
        DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GhostDotBrushProperty =
        DependencyProperty.Register(nameof(GhostDotBrush), typeof(Brush), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double DotSize
    {
        get => (double)GetValue(DotSizeProperty);
        set => SetValue(DotSizeProperty, value);
    }

    public double DotSpacing
    {
        get => (double)GetValue(DotSpacingProperty);
        set => SetValue(DotSpacingProperty, value);
    }

    public double CharSpacing
    {
        get => (double)GetValue(CharSpacingProperty);
        set => SetValue(CharSpacingProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public Brush? GhostDotBrush
    {
        get => (Brush?)GetValue(GhostDotBrushProperty);
        set => SetValue(GhostDotBrushProperty, value);
    }

    private const int GlyphCols = 5;
    private const int GlyphRows = 7;

    protected override Size MeasureOverride(Size availableSize)
    {
        string text = (Text ?? string.Empty).ToUpperInvariant();
        if (text.Length == 0)
            return new Size(0, 0);

        double step = DotSize + DotSpacing;
        double glyphW = GlyphCols * DotSize + (GlyphCols - 1) * DotSpacing;
        double totalH = GlyphRows * DotSize + (GlyphRows - 1) * DotSpacing;

        double totalW = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            totalW += c == ' ' ? step * 2.5 : glyphW;
            if (i < text.Length - 1)
                totalW += CharSpacing;
        }

        return new Size(Math.Ceiling(totalW), Math.Ceiling(totalH));
    }

    protected override void OnRender(DrawingContext dc)
    {
        string text = (Text ?? string.Empty).ToUpperInvariant();
        if (text.Length == 0) return;

        double step = DotSize + DotSpacing;
        double radius = DotSize / 2.0;
        double glyphW = GlyphCols * DotSize + (GlyphCols - 1) * DotSpacing;
        Brush fg = Foreground ?? Brushes.White;
        Brush? ghost = GhostDotBrush;

        double cursorX = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == ' ')
            {
                cursorX += step * 2.5 + CharSpacing;
                continue;
            }

            var glyph = GetGlyph(c);
            for (int r = 0; r < GlyphRows; r++)
            {
                byte rowBits = glyph[r];
                double cy = r * step + radius;
                for (int col = 0; col < GlyphCols; col++)
                {
                    bool on = ((rowBits >> (GlyphCols - 1 - col)) & 1) != 0;
                    double cx = cursorX + col * step + radius;
                    if (on)
                    {
                        dc.DrawEllipse(fg, null, new Point(cx, cy), radius, radius);
                    }
                    else if (ghost is not null)
                    {
                        dc.DrawEllipse(ghost, null, new Point(cx, cy), radius * 0.65, radius * 0.65);
                    }
                }
            }

            cursorX += glyphW + CharSpacing;
        }
    }

    private static byte[] GetGlyph(char c) => Glyphs.TryGetValue(c, out var g) ? g : Glyphs[' '];

    private static readonly Dictionary<char, byte[]> Glyphs = new()
    {
        [' '] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
        ['0'] = new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E },
        ['1'] = new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E },
        ['2'] = new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F },
        ['3'] = new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x01, 0x11, 0x0E },
        ['4'] = new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 },
        ['5'] = new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E },
        ['6'] = new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E },
        ['7'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 },
        ['8'] = new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E },
        ['9'] = new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C },
        ['A'] = new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
        ['B'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E },
        ['C'] = new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E },
        ['D'] = new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C },
        ['E'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F },
        ['F'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 },
        ['G'] = new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F },
        ['H'] = new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
        ['I'] = new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E },
        ['J'] = new byte[] { 0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C },
        ['K'] = new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 },
        ['L'] = new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F },
        ['M'] = new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 },
        ['N'] = new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 },
        ['O'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
        ['P'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 },
        ['Q'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D },
        ['R'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 },
        ['S'] = new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E },
        ['T'] = new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
        ['U'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
        ['V'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 },
        ['W'] = new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 },
        ['X'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 },
        ['Y'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 },
        ['Z'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F },
        ['%'] = new byte[] { 0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03 },
        ['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C },
        ['-'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
        ['–'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
        ['—'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
        ['+'] = new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 },
        ['/'] = new byte[] { 0x01, 0x01, 0x02, 0x04, 0x08, 0x10, 0x10 },
        [':'] = new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 },
        ['('] = new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 },
        [')'] = new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 },
        ['&'] = new byte[] { 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D }
    };
}
