using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Tasklark.Win;

namespace Tasklark.App.Ui;

/// <summary>The small bird that sits at the edge of the screen. It takes no keys, and can be dragged anywhere.</summary>
public partial class BirdWindow : Window
{
    internal const int NoActivate = 0x08000000, ToolWindow = 0x80, ClickThrough = 0x20;
    /// <summary>From the middle of the bird to the edge of the screen.</summary>
    private const double Inset = 10 + 24;

    private readonly Host _host;
    private Point? _pressedAt;
    private bool _dragged;

    public event Action? Pressed;
    public event Action? MenuAsked;
    public UIElement Button => Menu;

    public BirdWindow(Host host)
    {
        _host = host;
        InitializeComponent();
        Resources.MergedDictionaries.Add(Theme.Night);
        SourceInitialized += (_, _) => SetStyle(this, NoActivate | ToolWindow, true);
        Menu.PreviewMouseLeftButtonDown += (_, e) => (_pressedAt, _dragged) = (e.GetPosition(this), false);
        Menu.PreviewMouseMove += OnDrag;
        Menu.Click += (_, _) => { if (!_dragged) Pressed?.Invoke(); };
        Menu.MouseRightButtonUp += (_, _) => MenuAsked?.Invoke();
        MouseEnter += (_, _) => { Opacity = 1; Grow(1.08); };
        MouseLeave += (_, _) => Grow(1);
    }

    internal static void SetStyle(Window window, int style, bool on)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var now = (int)Native.GetWindowLongPtrW(handle, -20);
        Native.SetWindowLongPtrW(handle, -20, on ? now | style : now & ~style);
    }

    /// <summary>Where it is on the screen, with its shadow.</summary>
    public Rect Place => new(Left, Top, Width, Height);

    /// <summary>Puts it where it belongs.</summary>
    public void Settle()
    {
        var area = SystemParameters.WorkArea;
        var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // The screen it was on may be gone.
        Left = Math.Clamp(_host.Settings.BirdX ?? area.Right - Inset, all.Left + Inset, Math.Max(all.Left + Inset, all.Right - Inset)) - Width / 2;
        Top = Math.Clamp(_host.Settings.BirdY ?? area.Bottom - Inset, all.Top + Inset, Math.Max(all.Top + Inset, all.Bottom - Inset)) - Height / 2;
    }

    /// <summary>A thin ring: it listens for its name. A full one: what is said now is for it.</summary>
    public void Show(bool listens, bool awake, bool works)
    {
        Ring.Visibility = listens || awake || works ? Visibility.Visible : Visibility.Collapsed;
        Ring.StrokeThickness = awake || works ? 2.5 : 1.5;
        Ring.Opacity = awake || works ? 1 : 0.5;
        Lark.Flies = works;
    }

    public void Flutter() => Lark.Flutter();

    /// <summary>There is a new version.</summary>
    public bool HasNews { set => News.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    private void Grow(double to)
    {
        var how = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Growing.Moves ? 160 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Size.BeginAnimation(ScaleTransform.ScaleXProperty, how);
        Size.BeginAnimation(ScaleTransform.ScaleYProperty, how);
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressedAt is not { } from || (e.GetPosition(this) - from).Length < 5) return;
        (_pressedAt, _dragged) = (null, true);
        Menu.ReleaseMouseCapture();
        DragMove();
        (_host.Settings.BirdX, _host.Settings.BirdY) = (Left + Width / 2, Top + Height / 2);
        _host.Settings.Save();
        Settle();
    }
}
