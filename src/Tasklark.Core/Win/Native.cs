using System.Runtime.InteropServices;
using System.Text;

namespace Tasklark.Win;

/// <summary>The parts of Win32 that Tasklark uses.</summary>
public static partial class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Pt { public int X, Y; }

    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] public static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(Pt point);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Pt point);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll")] public static extern nint SetWindowLongPtrW(nint window, int index, nint value);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] public static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out Rect value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private delegate bool EnumProc(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, EnumProc callback, nint parameter);

    public static List<nint> TopWindows()
    {
        var all = new List<nint>();
        EnumWindows((w, _) => { all.Add(w); return true; }, 0);
        return all;
    }

    public static List<nint> ChildWindows(nint parent)
    {
        var all = new List<nint>();
        EnumChildWindows(parent, (w, _) => { all.Add(w); return true; }, 0);
        return all;
    }

    public static string TitleOf(nint window)
    {
        var text = new StringBuilder(512);
        GetWindowTextW(window, text, text.Capacity);
        return text.ToString();
    }

    public static string ClassOf(nint window)
    {
        var text = new StringBuilder(256);
        GetClassNameW(window, text, text.Capacity);
        return text.ToString();
    }

    public static nint Root(nint window) => GetAncestor(window, 2);

    /// <summary>The window as it shows, without the invisible resize border.</summary>
    public static Box BoundsOf(nint window)
    {
        if (DwmGetWindowAttribute(window, 9, out Rect r, Marshal.SizeOf<Rect>()) != 0) GetWindowRect(window, out r);
        return new Box(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>Hidden by Windows although it says it is visible: a suspended Store app, or on another desktop.</summary>
    public static bool IsCloaked(nint window) => DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0;

    public static bool IsTopmost(nint window) => ((long)GetWindowLongPtrW(window, -20) & 0x8) != 0;

    public static bool IsAppWindow(nint window) =>
        IsWindowVisible(window) && !IsCloaked(window) && TitleOf(window).Length > 0
        // Some apps keep a window of a few pixels for themselves; nobody works in one.
        && (IsIconic(window) || BoundsOf(window) is { Width: >= 100, Height: >= 60 })
        && ((long)GetWindowLongPtrW(window, -20) & 0x80) == 0 && ClassOf(window) is not ("Progman" or "WorkerW" or "Shell_TrayWnd");

    // Menu bars ------------------------------------------------------------------

    [DllImport("user32.dll")] public static extern nint GetMenu(nint window);
    [DllImport("user32.dll")] public static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] public static extern nint GetSubMenu(nint menu, int position);
    [DllImport("user32.dll")] public static extern uint GetMenuItemID(nint menu, int position);
    [DllImport("user32.dll")] public static extern uint GetMenuState(nint menu, uint position, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuStringW(nint menu, uint position, StringBuilder text, int max, uint flags);

    /// <summary>"Save &amp;As...\tCtrl+S" as "Save As".</summary>
    public static string MenuText(nint menu, int position)
    {
        var text = new StringBuilder(256);
        GetMenuStringW(menu, (uint)position, text, text.Capacity, 0x400);
        return text.ToString().Split('\t')[0].Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&').TrimEnd('.', '\u2026', ' ');
    }

    // Processes ----------------------------------------------------------------

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int size);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int returned);

    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint process, out long began, out long ended, out long kernel, out long user);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, [Out] nint[] basics, int size, out int returned);

    /// <summary>The program at the other end of a pipe; 0 when Windows does not say.</summary>
    public static uint ClientOf(Microsoft.Win32.SafeHandles.SafePipeHandle pipe) => GetNamedPipeClientProcessId(pipe, out var process) ? process : 0;

    /// <summary>The program that started another; 0 when it has ended.</summary>
    public static uint ParentOf(uint processId)
    {
        var process = OpenProcess(0x1000, false, processId);
        if (process == 0) return 0;
        try
        {
            var basics = new nint[6];
            return NtQueryInformationProcess(process, 0, basics, basics.Length * nint.Size, out _) == 0 ? (uint)basics[5] : 0;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>When a program began, in the ticks of Windows; 0 when it has ended.</summary>
    private static long BeganAt(uint processId)
    {
        var process = OpenProcess(0x1000, false, processId);
        if (process == 0) return 0;
        try { return GetProcessTimes(process, out var began, out _, out _, out _) ? began : 0; }
        finally { CloseHandle(process); }
    }

    public static string ExeOf(uint processId)
    {
        var process = OpenProcess(0x1000, false, processId);
        if (process == 0) return "";
        try
        {
            var name = new StringBuilder(1024);
            var size = name.Capacity;
            return QueryFullProcessImageNameW(process, 0, name, ref size) ? name.ToString() : "";
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Null when Windows does not say, which it does not for protected processes.</summary>
    public static bool? IsElevated(uint processId)
    {
        var process = OpenProcess(0x1000, false, processId);
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, 8, out var token)) return null;
            try { return GetTokenInformation(token, 20, out var elevated, 4, out _) ? elevated != 0 : null; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    // The desktop that takes input -----------------------------------------------

    [DllImport("user32.dll", SetLastError = true)] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);

    /// <summary>True while the lock screen or an administrator prompt has the screen to itself.</summary>
    public static bool IsSecureDesktop()
    {
        var desktop = OpenInputDesktop(0, false, 0x0001);
        if (desktop == 0) return true;
        CloseDesktop(desktop);
        return false;
    }

    // Input ------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyInput Key;
    }

    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanW(char c);

    private static Input KeyEvent(ushort key, bool up)
    {
        // Arrows, Home, Delete and the like need the extended flag, or a number pad answers.
        var extended = key is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x5B or 0x5D;
        return new Input
        {
            Type = 1,
            Data = new InputUnion { Key = new KeyInput { Key = key, Scan = (ushort)MapVirtualKeyW(key, 0), Flags = (up ? 2u : 0) | (extended ? 1u : 0) } },
        };
    }

    private static Input CharEvent(char c, bool up) =>
        new() { Type = 1, Data = new InputUnion { Key = new KeyInput { Scan = c, Flags = 4u | (up ? 2u : 0) } } };

    private static Input MouseEvent(uint flags, uint data = 0) => new() { Type = 0, Data = new InputUnion { Mouse = new MouseInput { Flags = flags, Data = data } } };

    private static bool Send(List<Input> inputs) => SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<Input>()) == inputs.Count;

    /// <summary>
    /// Windows lets only the app that was touched last bring a window to the front, and who is only spoken to was never touched.
    /// A mouse movement of no length counts as a touch, and no other app notices it. What is started next may come to the front too.
    /// </summary>
    public static void TakeTurn()
    {
        Send([MouseEvent(0)]);
        AllowSetForegroundWindow(-1);
    }

    public static bool SendKeys(KeyCombo keys)
    {
        var modifiers = new List<ushort>();
        if (keys.Ctrl) modifiers.Add(0x11);
        if (keys.Alt) modifiers.Add(0x12);
        if (keys.Shift) modifiers.Add(0x10);
        if (keys.Win) modifiers.Add(0x5B);
        var key = keys.VirtualKey;
        if (key == 0)
        {
            if (modifiers.Count == 0) return SendText(keys.Key);
            var scan = VkKeyScanW(keys.Key[0]);
            if (scan == -1) return false;
            key = (ushort)(scan & 0xFF);
            if ((scan & 0x100) != 0 && !keys.Shift) modifiers.Add(0x10);
        }
        // Keys the person still holds would change what arrives.
        List<Input> inputs = [.. HeldModifiers().Select(m => KeyEvent(m, true))];
        inputs.AddRange(modifiers.Select(m => KeyEvent(m, false)));
        inputs.Add(KeyEvent(key, false));
        inputs.Add(KeyEvent(key, true));
        inputs.AddRange(Enumerable.Reverse(modifiers).Select(m => KeyEvent(m, true)));
        return Send(inputs);
    }

    private static IEnumerable<ushort> HeldModifiers() =>
        new ushort[] { 0x11, 0x12, 0x10, 0x5B, 0x5C }.Where(k => (GetAsyncKeyState(k) & 0x8000) != 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadWindows { public int Size, Flags; public nint Active, Focus, Capture, Menu, Move, Caret; public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadWindows info);
    [StructLayout(LayoutKind.Sequential)]
    public struct PowerStatus { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out PowerStatus status);

    /// <summary>A setting of Windows was changed: every window may look at it again. One that hangs is not waited for.</summary>
    public static void TellAll(string setting) => Task.Run(() => SendMessageTimeoutW(0xFFFF, 0x1A, 0, setting, 2, 300, out _));

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeoutW(nint window, uint message, nint w, string text, uint flags, uint wait, out nint result);

    /// <summary>
    /// Hands the text to a plain text box of Windows in one piece, where the cursor is or for what is selected.
    /// Notepad mixes up letters that come as fast keys. False when the focus is in another kind of field.
    /// </summary>
    public static bool InsertText(nint window, string text)
    {
        var info = new ThreadWindows { Size = Marshal.SizeOf<ThreadWindows>() };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(window, out _), ref info) || info.Focus == 0) return false;
        var name = new StringBuilder(64);
        GetClassNameW(info.Focus, name, name.Capacity);
        // The style 0x800 is that of a box for reading only.
        if (name.ToString() is not "Edit" and not "RichEditD2DPT" || (GetWindowLongPtrW(info.Focus, -16) & 0x800) != 0) return false;
        return SendMessageTimeoutW(info.Focus, 0xC2, 1, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), 2, 3000, out _) != 0;
    }

    /// <summary>Types characters, whatever the keyboard layout. A line break is Enter and a tab is Tab.</summary>
    public static bool SendText(string text)
    {
        var inputs = HeldModifiers().Select(m => KeyEvent(m, true)).ToList();
        foreach (var c in text.Replace("\r\n", "\n"))
        {
            if (c is '\n' or '\t')
            {
                var key = (ushort)(c == '\n' ? 0x0D : 0x09);
                inputs.Add(KeyEvent(key, false));
                inputs.Add(KeyEvent(key, true));
                continue;
            }
            inputs.Add(CharEvent(c, false));
            inputs.Add(CharEvent(c, true));
        }
        return Send(inputs);
    }

    public static bool Click(int x, int y)
    {
        if (!SetCursorPos(x, y)) return false;
        Thread.Sleep(15);
        return Send([MouseEvent(2), MouseEvent(4)]);
    }

    /// <summary>A real movement, which a drawing app follows point by point; a pointer that is only set somewhere may skip points.</summary>
    public static bool MoveTo(int x, int y)
    {
        // Shares of all screens together, in steps of 1/65536.
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        if (width < 2 || height < 2) return SetCursorPos(x, y);
        var move = MouseEvent(0x0001 | 0x8000 | 0x4000 | 0x2000);
        move.Data.Mouse.X = (int)Math.Ceiling((x - left) * 65536.0 / width);
        move.Data.Mouse.Y = (int)Math.Ceiling((y - top) * 65536.0 / height);
        return Send([move]);
    }

    public static bool Wheel(int clicks) => Send([MouseEvent(0x800, unchecked((uint)(clicks * 120)))]);
    public static bool MouseDown() => Send([MouseEvent(2)]);
    public static bool MouseUp() => Send([MouseEvent(4)]);

    // Watching the person's own input ------------------------------------------------

    public delegate nint HookProc(int code, nint w, nint l);
    [DllImport("user32.dll")] public static extern nint SetWindowsHookExW(int kind, HookProc callback, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);

    [StructLayout(LayoutKind.Sequential)] public struct MouseHook { public Pt Point; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyHook { public uint Key, Scan, Flags, Time; public nint Extra; }

    public delegate void WinEventProc(nint hook, uint e, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] public static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(nint hook);

    // A child process that never outlives this one -----------------------------------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint job, int kind, nint info, uint size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] private static extern bool IsProcessInJob(nint process, nint job, out bool result);

    private static readonly Lazy<nint> Job = new(NewJob);

    private static nint NewJob()
    {
        var job = CreateJobObjectW(0, null);
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION is 144 bytes on x64; LimitFlags are at 16, and 0x2000 is KILL_ON_JOB_CLOSE.
        var info = Marshal.AllocHGlobal(144);
        try
        {
            for (var i = 0; i < 144; i++) Marshal.WriteByte(info, i, 0);
            Marshal.WriteInt32(info, 16, 0x2000);
            SetInformationJobObject(job, 9, info, 144);
        }
        finally { Marshal.FreeHGlobal(info); }
        return job;
    }

    public static void EndWithUs(System.Diagnostics.Process process) => AssignProcessToJobObject(Job.Value, process.Handle);

    /// <summary>A process and all that it starts. They end when this is disposed, or when Tasklark does.</summary>
    public sealed class ProcessGroup : IDisposable
    {
        private readonly Lock _gate = new();
        private nint _job = NewJob();

        public bool Add(System.Diagnostics.Process process) { lock (_gate) return _job != 0 && AssignProcessToJobObject(_job, process.Handle); }

        public bool Has(uint processId)
        {
            var process = OpenProcess(0x1000, false, processId);
            if (process == 0) return false;
            try { lock (_gate) return _job != 0 && IsProcessInJob(process, _job, out var isIn) && isIn; }
            finally { CloseHandle(process); }
        }

        /// <summary>
        /// Whether a program of this group started it. Windows takes what the short command of a Store app starts out of
        /// the group of its caller, and still tells who that was.
        /// </summary>
        public bool HasStarterOf(uint processId)
        {
            var starter = ParentOf(processId);
            // One that began later only got the number of a program that has ended.
            return starter != 0 && Has(starter) && BeganAt(starter) is var began && began != 0 && began <= BeganAt(processId);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_job != 0) CloseHandle(_job);
                _job = 0;
            }
        }
    }
}
