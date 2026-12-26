using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tasklark.App.Ui;

/// <summary>The lark. Its wings beat while it works.</summary>
public partial class Bird : UserControl
{
    private bool _flies;

    public Bird() => InitializeComponent();

    public bool Flies
    {
        set
        {
            if (_flies == (value && Growing.Moves)) return;
            _flies = value && Growing.Moves;
            Beat(Near, 11, -13);
            Beat(Far, 7, -9);
        }
    }

    /// <summary>One beat: it was called.</summary>
    public void Flutter()
    {
        if (_flies || !Growing.Moves) return;
        foreach (var (wing, down) in new[] { (Near, 14.0), (Far, 9.0) })
            wing.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, down, TimeSpan.FromMilliseconds(110)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop });
    }

    private void Beat(RotateTransform wing, double down, double up) => wing.BeginAnimation(RotateTransform.AngleProperty, !_flies ? null
        : new DoubleAnimation(up, down, TimeSpan.FromMilliseconds(260)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
}
