using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace BoxProxyPC.Controls;

/// <summary>圆环指标（概览页：当前出口延迟），自绘避免额外依赖。</summary>
public class RingControl : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingControl), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(nameof(CenterText), typeof(string), typeof(RingControl), new FrameworkPropertyMetadata("--", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SubTextProperty = DependencyProperty.Register(nameof(SubText), typeof(string), typeof(RingControl), new FrameworkPropertyMetadata("ms", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(RingControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string CenterText { get => (string)GetValue(CenterTextProperty); set => SetValue(CenterTextProperty, value); }
    public string SubText { get => (string)GetValue(SubTextProperty); set => SetValue(SubTextProperty, value); }
    public Brush BarBrush { get => (Brush)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double size = Math.Min(w, h);
        var center = new Point(w / 2, h / 2);
        double radius = size / 2 - 4;
        var trackPen = new Pen(new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        double v = Math.Clamp(Value, 0, 100);
        var bar = BarBrush ?? Brushes.White;
        if (v > 0.5)
        {
            double angle = 359.9 * v / 100.0;
            double startRad = -Math.PI / 2;
            double endRad = startRad + angle * Math.PI / 180.0;
            var p1 = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
            var p2 = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(p1, false, false);
                ctx.ArcTo(p2, new Size(radius, radius), 0, angle > 180, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(bar, 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var text = new FormattedText(CenterText ?? "--", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 21, Brushes.White, dpi);
        dc.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2 - 5));
        var subTf = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var sub = new FormattedText(SubText ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, subTf, 8.5, new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), dpi);
        dc.DrawText(sub, new Point(center.X - sub.Width / 2, center.Y + 10));
    }
}
