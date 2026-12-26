using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tasklark.App.Ui;

public enum WaveMode { Still, Hears, Works }

/// <summary>A few bars that move with the voice while it listens, and like a breath while it works.</summary>
public sealed class Wave : FrameworkElement
{
    private const int Bars = 9;
    private const double Thick = 3, Gap = 3.2;
    /// <summary>The middle moves most.</summary>
    private static readonly double[] Share = [0.32, 0.5, 0.72, 0.9, 1, 0.86, 0.68, 0.46, 0.3];

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Wave), new FrameworkPropertyMetadata(Brushes.Gold, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly double[] _now = new double[Bars];
    private readonly Random _random = new(7);
    private readonly double[] _wobble = new double[Bars];
    private double _level, _time;
    private WaveMode _mode;

    public Wave()
    {
        (Width, Height) = (Bars * Thick + (Bars - 1) * Gap, 26);
        _timer.Tick += (_, _) => Move();
        IsVisibleChanged += (_, _) => Wake();
    }

    public WaveMode Mode { get => _mode; set { if (_mode != value) { _mode = value; Wake(); } } }

    /// <summary>For a picture: as if somebody had been speaking.</summary>
    public void Settle(double level) { Hear(level); for (var i = 0; i < 8; i++) { _level = level; Move(); } _timer.Stop(); }

    public void Hear(double level)
    {
        // Quiet speech should be seen too.
        _level = Math.Max(_level, Math.Min(1, Math.Sqrt(Math.Max(0, level - 0.01)) * 1.25));
        if (_level > 0.04) Wake();
    }

    private void Wake()
    {
        if (!IsVisible) _timer.Stop();
        else if (!_timer.IsEnabled) { _timer.Start(); InvalidateVisual(); }
    }

    private void Move()
    {
        _time += 0.033;
        var rests = true;
        for (var i = 0; i < Bars; i++)
        {
            if (_random.NextDouble() < 0.35) _wobble[i] = 0.55 + 0.45 * _random.NextDouble();
            var goal = _mode switch
            {
                WaveMode.Hears => _level * Share[i] * _wobble[i],
                WaveMode.Works when Growing.Moves => 0.16 + 0.34 * Math.Max(0, Math.Sin(_time * 5.2 - i * 0.62)),
                WaveMode.Works => 0.3 * Share[i],
                _ => 0,
            };
            _now[i] += (goal - _now[i]) * (goal > _now[i] ? 0.6 : 0.24);
            if (Math.Abs(goal - _now[i]) > 0.01) rests = false;
        }
        _level *= 0.82;
        InvalidateVisual();
        // Nobody speaks: nothing to draw, and no work for the PC.
        if (rests && _level < 0.02 && !(_mode == WaveMode.Works && Growing.Moves)) _timer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        for (var i = 0; i < Bars; i++)
        {
            var high = Thick + (ActualHeight - Thick) * Math.Clamp(_now[i], 0, 1);
            dc.DrawRoundedRectangle(Fill, null, new Rect(i * (Thick + Gap), (ActualHeight - high) / 2, Thick, high), Thick / 2, Thick / 2);
        }
    }
}
