using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NothingAudioHub.Core.Dsp;
using NothingAudioHub.Core.Models;

namespace NothingAudioHub.App.Controls;

/// <summary>
/// Interactive 20 Hz - 20 kHz logarithmic Lab Frequency Response visualizer.
/// Plots the SoundGuys B&amp;K 5128 dashed stock baseline vs. the solid Nothing Red
/// corrected output curve with real-time mouse crosshair inspection and band markers.
/// </summary>
public sealed class FrequencyResponseGraph : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty =
        DependencyProperty.Register(nameof(Samples), typeof(IReadOnlyList<FrequencyCurveSample>), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveBandsProperty =
        DependencyProperty.Register(nameof(ActiveBands), typeof(IReadOnlyList<PeqBand>), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowBandNodesProperty =
        DependencyProperty.Register(nameof(ShowBandNodes), typeof(bool), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridLineBrushProperty =
        DependencyProperty.Register(nameof(GridLineBrush), typeof(Brush), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x2C)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AxisTextBrushProperty =
        DependencyProperty.Register(nameof(AxisTextBrush), typeof(Brush), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x98)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StockCurveBrushProperty =
        DependencyProperty.Register(nameof(StockCurveBrush), typeof(Brush), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x74, 0x74, 0x82)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty =
        DependencyProperty.Register(nameof(AccentBrush), typeof(Brush), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0xD7, 0x19, 0x21)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TooltipBackgroundBrushProperty =
        DependencyProperty.Register(nameof(TooltipBackgroundBrush), typeof(Brush), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(235, 0x14, 0x14, 0x18)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PrimaryTextBrushProperty =
        DependencyProperty.Register(nameof(PrimaryTextBrush), typeof(Brush), typeof(FrequencyResponseGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<FrequencyCurveSample>? Samples
    {
        get => (IReadOnlyList<FrequencyCurveSample>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public IReadOnlyList<PeqBand>? ActiveBands
    {
        get => (IReadOnlyList<PeqBand>?)GetValue(ActiveBandsProperty);
        set => SetValue(ActiveBandsProperty, value);
    }

    public bool ShowBandNodes
    {
        get => (bool)GetValue(ShowBandNodesProperty);
        set => SetValue(ShowBandNodesProperty, value);
    }

    public Brush GridLineBrush
    {
        get => (Brush)GetValue(GridLineBrushProperty);
        set => SetValue(GridLineBrushProperty, value);
    }

    public Brush AxisTextBrush
    {
        get => (Brush)GetValue(AxisTextBrushProperty);
        set => SetValue(AxisTextBrushProperty, value);
    }

    public Brush StockCurveBrush
    {
        get => (Brush)GetValue(StockCurveBrushProperty);
        set => SetValue(StockCurveBrushProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public Brush TooltipBackgroundBrush
    {
        get => (Brush)GetValue(TooltipBackgroundBrushProperty);
        set => SetValue(TooltipBackgroundBrushProperty, value);
    }

    public Brush PrimaryTextBrush
    {
        get => (Brush)GetValue(PrimaryTextBrushProperty);
        set => SetValue(PrimaryTextBrushProperty, value);
    }

    private const double MinHz = 20.0;
    private const double MaxHz = 20000.0;
    private const double MinDb = -14.0;
    private const double MaxDb = 16.0;

    private static readonly double LogMin = Math.Log10(MinHz);
    private static readonly double LogMax = Math.Log10(MaxHz);

    private static readonly (double Hz, string Label)[] FreqTicks =
    {
        (20, "20"),
        (50, "50"),
        (100, "100"),
        (200, "200"),
        (500, "500"),
        (1000, "1k"),
        (2000, "2k"),
        (5000, "5k"),
        (10000, "10k"),
        (20000, "20k")
    };

    private static readonly double[] DbTicks = { -12, -6, 0, 6, 12 };

    private Point? _hoverPoint;

    public FrequencyResponseGraph()
    {
        ClipToBounds = true;
        Cursor = Cursors.Cross;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _hoverPoint = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverPoint = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 40 || h < 40) return;

        // Transparent hit-test fill so hover events work across entire canvas
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        const double padLeft = 30.0;
        const double padRight = 10.0;
        const double padTop = 10.0;
        const double padBottom = 22.0;

        var plot = new Rect(padLeft, padTop, Math.Max(10, w - padLeft - padRight), Math.Max(10, h - padTop - padBottom));

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var monoTypeface = new Typeface(new FontFamily("Consolas, Cascadia Mono, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        var gridPen = new Pen(GridLineBrush, 1.0);
        gridPen.Freeze();

        var zeroPen = new Pen(AxisTextBrush, 1.0) { DashStyle = new DashStyle(new[] { 2.0, 4.0 }, 0) };
        zeroPen.Freeze();

        // Horizontal dB hairlines
        foreach (double db in DbTicks)
        {
            double y = DbToY(db, plot);
            dc.DrawLine(Math.Abs(db) < 0.01 ? zeroPen : gridPen, new Point(plot.Left, y), new Point(plot.Right, y));

            string label = db > 0 ? $"+{db:0}" : $"{db:0}";
            var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTypeface, 9.0, AxisTextBrush, dpi);
            double labelY = Math.Clamp(y - ft.Height / 2.0, 0, Math.Max(0, plot.Bottom - ft.Height));
            dc.DrawText(ft, new Point(Math.Max(0, plot.Left - ft.Width - 5), labelY));
        }

        // Vertical log-frequency hairlines
        foreach (var (hz, label) in FreqTicks)
        {
            double x = HzToX(hz, plot);
            dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));

            var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTypeface, 8.5, AxisTextBrush, dpi);
            double lx = Math.Clamp(x - ft.Width / 2.0, plot.Left - 4, Math.Max(plot.Left - 4, w - ft.Width - 2));
            double ly = Math.Min(plot.Bottom + 4, Math.Max(0, h - ft.Height - 1));
            dc.DrawText(ft, new Point(lx, ly));
        }

        var samples = Samples;
        if (samples is null || samples.Count < 2) return;

        // Subtle red translucent correction delta fill between stock & corrected curves
        var deltaGeometry = new StreamGeometry();
        using (var ctx = deltaGeometry.Open())
        {
            ctx.BeginFigure(new Point(HzToX(samples[0].FrequencyHz, plot), DbToY(samples[0].StockDb, plot)), isFilled: true, isClosed: true);
            for (int i = 1; i < samples.Count; i++)
                ctx.LineTo(new Point(HzToX(samples[i].FrequencyHz, plot), DbToY(samples[i].StockDb, plot)), false, false);
            for (int i = samples.Count - 1; i >= 0; i--)
                ctx.LineTo(new Point(HzToX(samples[i].FrequencyHz, plot), DbToY(samples[i].CorrectedDb, plot)), false, false);
        }
        deltaGeometry.Freeze();

        var accentColor = (AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0xD7, 0x19, 0x21);
        var deltaFill = new SolidColorBrush(Color.FromArgb(30, accentColor.R, accentColor.G, accentColor.B));
        deltaFill.Freeze();
        dc.DrawGeometry(deltaFill, null, deltaGeometry);

        // Dashed B&K 5128 Stock curve
        var stockGeo = BuildCurveGeometry(samples, s => s.StockDb, plot);
        var stockPen = new Pen(StockCurveBrush, 1.35)
        {
            DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0),
            LineJoin = PenLineJoin.Round
        };
        stockPen.Freeze();
        dc.DrawGeometry(null, stockPen, stockGeo);

        // Solid Nothing Red Corrected Output curve
        var corrGeo = BuildCurveGeometry(samples, s => s.CorrectedDb, plot);
        var corrPen = new Pen(AccentBrush, 2.0)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        corrPen.Freeze();
        dc.DrawGeometry(null, corrPen, corrGeo);

        // Optional PEQ band markers when Custom 8-Band PEQ drawer is open
        if (ShowBandNodes && ActiveBands is not null)
        {
            var nodePen = new Pen(PrimaryTextBrush, 1.2);
            nodePen.Freeze();

            foreach (var band in ActiveBands)
            {
                double bx = HzToX(band.FrequencyHz, plot);
                var nearest = FindNearestSample(samples, band.FrequencyHz);
                double by = DbToY(nearest.CorrectedDb, plot);
                dc.DrawEllipse(AccentBrush, nodePen, new Point(bx, by), 3.4, 3.4);
            }
        }

        // Interactive hover crosshair & compact telemetry HUD
        if (_hoverPoint.HasValue && plot.Contains(_hoverPoint.Value))
        {
            double hx = _hoverPoint.Value.X;
            double hoverHz = XToHz(hx, plot);
            var sample = FindNearestSample(samples, hoverHz);

            double sx = HzToX(sample.FrequencyHz, plot);
            double syStock = DbToY(sample.StockDb, plot);
            double syCorr = DbToY(sample.CorrectedDb, plot);

            var crossPen = new Pen(AxisTextBrush, 0.85) { DashStyle = new DashStyle(new[] { 2.0, 2.0 }, 0) };
            crossPen.Freeze();
            dc.DrawLine(crossPen, new Point(sx, plot.Top), new Point(sx, plot.Bottom));

            dc.DrawEllipse(StockCurveBrush, null, new Point(sx, syStock), 2.8, 2.8);
            dc.DrawEllipse(AccentBrush, new Pen(PrimaryTextBrush, 1.0), new Point(sx, syCorr), 3.6, 3.6);

            string hzLabel = sample.FrequencyHz >= 1000.0
                ? string.Create(CultureInfo.InvariantCulture, $"{sample.FrequencyHz / 1000.0:0.00}kHz")
                : string.Create(CultureInfo.InvariantCulture, $"{sample.FrequencyHz:0}Hz");
            string hudText = string.Create(CultureInfo.InvariantCulture,
                $"{hzLabel}  STK {sample.StockDb:+0.0;-0.0;0.0}  EQ {sample.EqDeltaDb:+0.0;-0.0;0.0}  OUT {sample.CorrectedDb:+0.0;-0.0;0.0} dB");

            var hudFt = new FormattedText(hudText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTypeface, 9.0, PrimaryTextBrush, dpi);
            double boxW = hudFt.Width + 12;
            double boxH = hudFt.Height + 6;
            double boxX = sx + 8 + boxW <= plot.Right ? sx + 8 : Math.Max(plot.Left + 2, sx - boxW - 8);
            double boxY = plot.Top + 3;

            var hudBorder = new Pen(GridLineBrush, 1.0);
            hudBorder.Freeze();
            dc.DrawRoundedRectangle(TooltipBackgroundBrush, hudBorder, new Rect(boxX, boxY, boxW, boxH), 3, 3);
            dc.DrawText(hudFt, new Point(boxX + 6, boxY + 3));
        }
    }

    private static StreamGeometry BuildCurveGeometry(
        IReadOnlyList<FrequencyCurveSample> samples,
        Func<FrequencyCurveSample, double> selector,
        Rect plot)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(HzToX(samples[0].FrequencyHz, plot), DbToY(selector(samples[0]), plot)), false, false);
            for (int i = 1; i < samples.Count; i++)
            {
                ctx.LineTo(new Point(HzToX(samples[i].FrequencyHz, plot), DbToY(selector(samples[i]), plot)), true, true);
            }
        }
        geo.Freeze();
        return geo;
    }

    private static FrequencyCurveSample FindNearestSample(IReadOnlyList<FrequencyCurveSample> samples, double targetHz)
    {
        double logTarget = Math.Log10(Math.Clamp(targetHz, MinHz, MaxHz));
        FrequencyCurveSample best = samples[0];
        double bestDist = double.MaxValue;

        for (int i = 0; i < samples.Count; i++)
        {
            double d = Math.Abs(Math.Log10(samples[i].FrequencyHz) - logTarget);
            if (d < bestDist)
            {
                bestDist = d;
                best = samples[i];
            }
        }
        return best;
    }

    private static double HzToX(double hz, Rect plot)
    {
        double clamped = Math.Clamp(hz, MinHz, MaxHz);
        double t = (Math.Log10(clamped) - LogMin) / (LogMax - LogMin);
        return plot.Left + t * plot.Width;
    }

    private static double XToHz(double x, Rect plot)
    {
        double t = Math.Clamp((x - plot.Left) / Math.Max(plot.Width, 1.0), 0.0, 1.0);
        return Math.Pow(10.0, LogMin + t * (LogMax - LogMin));
    }

    private static double DbToY(double db, Rect plot)
    {
        double clamped = Math.Clamp(db, MinDb, MaxDb);
        double t = (clamped - MinDb) / (MaxDb - MinDb);
        return plot.Bottom - t * plot.Height;
    }
}
