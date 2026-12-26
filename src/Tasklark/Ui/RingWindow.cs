using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Tasklark.Win;

namespace Tasklark.App.Ui;

/// <summary>Rings around the controls in question: one for a step, several for "circle Copy and Paste".</summary>
public sealed class Rings
{
    private readonly List<RingWindow> _all = [];
    private readonly DispatcherTimer _end = new();

    public event Action? Gone;

    public Rings() => _end.Tick += (_, _) => { _end.Stop(); foreach (var ring in _all) ring.Hide(); Gone?.Invoke(); };

    public void Show(IReadOnlyList<(Box Around, string Name)> marks, int ms)
    {
        marks = [.. marks.Where(m => !m.Around.IsEmpty).Take(12)];
        while (_all.Count < marks.Count) _all.Add(new RingWindow());
        for (var i = 0; i < _all.Count; i++)
        {
            if (i < marks.Count) _all[i].Point(marks[i].Around, marks[i].Name);
            else _all[i].Hide();
        }
        Keep(ms);
    }

    /// <summary>For something shown and not done: leaves time to look.</summary>
    public void Stay() { if (_end.IsEnabled) Keep(5000); }

    private void Keep(int ms)
    {
        _end.Stop();
        _end.Interval = TimeSpan.FromMilliseconds(ms);
        _end.Start();
    }
}

/// <summary>A ring with the name of what is in it. Clicks go through it.</summary>
public sealed class RingWindow : Window
{
    private const int Gap = 5;
    private readonly TextBlock _name = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
    private readonly Border _tag, _ring;
    private nint _handle;

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);

    public RingWindow()
    {
        (WindowStyle, AllowsTransparency, Background, ShowInTaskbar, ShowActivated, Topmost, ResizeMode, Title) =
            (WindowStyle.None, true, Brushes.Transparent, false, false, true, ResizeMode.NoResize, "Tasklark ring");
        _ring = new Border { BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left };
        _ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
        _tag = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 4), HorizontalAlignment = HorizontalAlignment.Left, Child = _name };
        _tag.SetResourceReference(Border.BackgroundProperty, "Accent");
        _name.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
        var grid = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        Grid.SetRow(_ring, 1);
        grid.Children.Add(_tag);
        grid.Children.Add(_ring);
        Content = grid;
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLongPtrW(_handle, -20, Native.GetWindowLongPtrW(_handle, -20) | 0x08000000 | 0x80 | 0x20);
        };
    }

    /// <summary>`around` is in pixels of the screen, as Windows counts them.</summary>
    public void Point(Box around, string name)
    {
        _name.Text = Tasklark.Text.OneLine(name, 60);
        Show();
        // It goes to the right screen first: only there does it know how large a point is.
        Native.SetWindowPos(_handle, -1, around.X, around.Y, Math.Max(20, around.Width), Math.Max(20, around.Height), 0x0010);
        var scale = GetDpiForWindow(_handle) is > 0 and var dpi ? dpi / 96.0 : 1;
        _tag.Measure(new Size(400, 100));
        int tag = (int)Math.Ceiling(_tag.DesiredSize.Height * scale), wide = (int)Math.Ceiling(_tag.DesiredSize.Width * scale);
        _ring.Width = (around.Width + 2 * Gap) / scale;
        Native.SetWindowPos(_handle, -1, around.X - Gap, around.Y - Gap - tag, Math.Max(wide, around.Width + 2 * Gap), around.Height + 2 * Gap + tag, 0x0010);
    }
}
