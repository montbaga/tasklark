using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tasklark.App.Ui;

/// <summary>Takes the size of what is in it, but goes there smoothly, so that a panel opens like a wing and does not jump.</summary>
public sealed class Growing : Decorator
{
    private static readonly IEasingFunction Out = new QuinticEase { EasingMode = EasingMode.EaseOut }, Spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };

    public static readonly DependencyProperty WideProperty = DependencyProperty.Register(nameof(Wide), typeof(double), typeof(Growing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty HighProperty = DependencyProperty.Register(nameof(High), typeof(double), typeof(Growing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    /// <summary>Round corners, also for what is cut off while it grows.</summary>
    public double Corner { get; set; } = 28;

    private Size _goal;

    public double Wide { get => (double)GetValue(WideProperty); set => SetValue(WideProperty, value); }
    public double High { get => (double)GetValue(HighProperty); set => SetValue(HighProperty, value); }

    public static bool Moves => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    /// <summary>The size it starts from when it opens next.</summary>
    public void StartFrom(double side)
    {
        _goal = default;
        BeginAnimation(WideProperty, null);
        BeginAnimation(HighProperty, null);
        (Wide, High) = (side, side);
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size room)
    {
        if (Child is null) return default;
        Child.Measure(room);
        if (Child.DesiredSize != _goal)
        {
            var opens = Child.DesiredSize.Width > Wide;
            _goal = Child.DesiredSize;
            // Not from within the measuring.
            Dispatcher.BeginInvoke(() => { Go(WideProperty, _goal.Width, opens ? Spring : Out); Go(HighProperty, _goal.Height, Out); });
        }
        return new Size(Math.Min(room.Width, Math.Max(0, Wide)), Math.Min(room.Height, Math.Max(0, High)));
    }

    private void Go(DependencyProperty side, double to, IEasingFunction how)
    {
        if (!Moves || !IsVisible) { BeginAnimation(side, null); SetValue(side, to); return; }
        BeginAnimation(side, new DoubleAnimation(to, TimeSpan.FromMilliseconds(340)) { EasingFunction = how });
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is null) return size;
        var (w, h) = (Child.DesiredSize.Width, Math.Max(size.Height, Child.DesiredSize.Height));
        // The bird at the left stays where it is seen; the rest comes out from behind the edge.
        Child.Arrange(new Rect(0, 0, Math.Max(w, size.Width), h));
        Clip = new RectangleGeometry(new Rect(size), Corner, Corner);
        return size;
    }
}
