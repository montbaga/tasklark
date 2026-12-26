using System.Runtime.InteropServices;

namespace Tasklark.Win;

/// <summary>
/// Tells the person's own mouse and keys from those that programs send. While a request runs, their input
/// pauses it and Esc stops it; and only a real click or key answers a question about a risky step. Nothing is
/// recorded: a key other than Esc is only "a key".
/// </summary>
public sealed class InputWatch : IDisposable
{
    private readonly Native.HookProc _onMouse, _onKey;
    private nint _mouse, _keys;
    private long _lastRealPress;

    /// <summary>A click, a turn of the wheel or a key.</summary>
    public event Action? TookOver;
    public event Action? Escaped;

    public InputWatch() => (_onMouse, _onKey) = (OnMouse, OnKey);

    /// <summary>Needs a thread with a message loop.</summary>
    public void Start()
    {
        if (_mouse != 0) return;
        var module = Native.GetModuleHandleW(null);
        _mouse = Native.SetWindowsHookExW(14, _onMouse, module, 0);
        _keys = Native.SetWindowsHookExW(13, _onKey, module, 0);
    }

    public void Stop()
    {
        if (_mouse != 0) Native.UnhookWindowsHookEx(_mouse);
        if (_keys != 0) Native.UnhookWindowsHookEx(_keys);
        _mouse = _keys = 0;
    }

    public void Dispose() => Stop();

    /// <summary>
    /// True when the person just now clicked on Tasklark, or pressed a key with Tasklark in front. A click
    /// elsewhere does not count, or another program could wait for one and then press Confirm.
    /// </summary>
    public bool AnsweredJustNow => Environment.TickCount64 - Interlocked.Read(ref _lastRealPress) < 700;

    /// <summary>Clicks on Tasklark's own windows are answers, not a takeover.</summary>
    private static bool IsOwn(int x, int y) => IsOurs(Native.WindowFromPoint(new Native.Pt { X = x, Y = y }));
    private static bool IsOwnInFront() => IsOurs(Native.GetForegroundWindow());

    private static bool IsOurs(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var process);
        return process == Environment.ProcessId;
    }

    private nint OnMouse(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            var data = Marshal.PtrToStructure<Native.MouseHook>(l);
            if ((data.Flags & 3) == 0)
            {
                if (w is 0x0201 or 0x0204 or 0x0207 or 0x020A)
                {
                    if (!IsOwn(data.Point.X, data.Point.Y)) TookOver?.Invoke();
                    else if (w != 0x020A) Interlocked.Exchange(ref _lastRealPress, Environment.TickCount64);
                }
                else if (w is 0x0202 or 0x0205 && IsOwn(data.Point.X, data.Point.Y)) Interlocked.Exchange(ref _lastRealPress, Environment.TickCount64);
            }
        }
        return Native.CallNextHookEx(_mouse, code, w, l);
    }

    private nint OnKey(int code, nint w, nint l)
    {
        if (code >= 0 && w is 0x0100 or 0x0104)
        {
            var data = Marshal.PtrToStructure<Native.KeyHook>(l);
            if ((data.Flags & 0x10) == 0)
            {
                if (IsOwnInFront()) Interlocked.Exchange(ref _lastRealPress, Environment.TickCount64);
                if (data.Key == 0x1B) Escaped?.Invoke();
                // Holding Ctrl or Alt alone is no takeover, and may be the start of a shortcut of ours.
                else if (data.Key is not (0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C)) TookOver?.Invoke();
            }
        }
        return Native.CallNextHookEx(_keys, code, w, l);
    }
}
