using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace PakForge.Controls;

public sealed class WaveformControl : Control
{
    public static readonly StyledProperty<float[]?> PeaksProperty =
        AvaloniaProperty.Register<WaveformControl, float[]?>(nameof(Peaks));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<WaveformControl, double>(nameof(Progress));

    public event Action<double>? SeekRequested;

    private bool _isDragging;

    private static readonly IBrush PlayedBrush = new SolidColorBrush(Color.Parse("#38BDF8"));
    private static readonly IBrush UnplayedBrush = new SolidColorBrush(Color.Parse("#263449"));
    private static readonly IPen CenterLinePen = new Pen(new SolidColorBrush(Color.Parse("#1C2636")), 1);
    private static readonly IPen PlayheadPen = new Pen(new SolidColorBrush(Color.Parse("#F8FAFC")), 1.5);

    static WaveformControl()
    {
        AffectsRender<WaveformControl>(PeaksProperty, ProgressProperty);
    }

    public float[]? Peaks
    {
        get => GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _isDragging = true;
        e.Pointer.Capture(this);
        EmitSeek(e.GetPosition(this).X);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDragging) return;
        EmitSeek(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging) return;
        _isDragging = false;
        e.Pointer.Capture(null);
    }

    private void EmitSeek(double x)
    {
        if (Bounds.Width <= 1) return;
        double ratio = Math.Clamp(x / Bounds.Width, 0.0, 1.0);
        SeekRequested?.Invoke(ratio);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w <= 2 || h <= 2) return;

        double midY = h * 0.5;
        context.DrawLine(CenterLinePen, new Point(0, midY), new Point(w, midY));

        var peaks = Peaks;
        if (peaks == null || peaks.Length == 0) return;

        double progress = Math.Clamp(Progress, 0.0, 1.0);
        double playheadX = progress * w;

        double step = w / peaks.Length;
        double barW = Math.Max(1.5, step * 0.68);
        double maxHalfH = (h * 0.44);

        for (int i = 0; i < peaks.Length; i++)
        {
            double x = i * step + (step - barW) * 0.5;
            double barHalf = Math.Max(1.5, peaks[i] * maxHalfH);
            var rect = new Rect(x, midY - barHalf, barW, barHalf * 2.0);
            var brush = (x + barW * 0.5) <= playheadX ? PlayedBrush : UnplayedBrush;
            context.FillRectangle(brush, rect, 1.2f);
        }

        if (progress > 0 && progress < 1)
        {
            context.DrawLine(PlayheadPen, new Point(playheadX, 6), new Point(playheadX, h - 6));
        }
    }
}
