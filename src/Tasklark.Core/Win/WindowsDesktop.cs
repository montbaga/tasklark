using Microsoft.VisualBasic.FileIO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Interop.UIAutomationClient;
using global::Windows.Globalization;
using global::Windows.Graphics.Imaging;
using global::Windows.Media.Ocr;

namespace Tasklark.Win;

/// <summary>
/// Does the steps. A control is worked through UI Automation where it has a pattern for it, which moves no
/// mouse and works under another window; the mouse and the keyboard are for the rest, and only while the
/// right window is in front.
/// </summary>
public sealed class WindowsDesktop : IDesktop, IDisposable
{
    private readonly ScreenReader _reader = new();
    private readonly Native.WinEventProc _onForeground;
    private readonly nint _hook;
    private nint _lastFront;

    public event Action? FrontChanged;
    /// <summary>Lets clicks through Tasklark's own bar until disposed.</summary>
    public Func<IDisposable>? StepAside { get; set; }

    /// <summary>Create on a thread with a message loop: the front window is reported there.</summary>
    public WindowsDesktop()
    {
        _onForeground = (_, _, window, _, _, _, _) => { if (Note(window)) FrontChanged?.Invoke(); };
        _hook = Native.SetWinEventHook(3, 3, 0, _onForeground, 0, 0, 0);
        Note(Native.GetForegroundWindow());
    }

    public void Dispose() => Native.UnhookWinEvent(_hook);

    private bool Note(nint window)
    {
        window = Native.Root(window);
        if (window == 0 || IsOurs(window) || !Native.IsAppWindow(window)) return false;
        _lastFront = window;
        return true;
    }

    private static bool IsOurs(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var process);
        return process == Environment.ProcessId;
    }

    public WindowInfo? FrontWindow()
    {
        Note(Native.GetForegroundWindow());
        if (_lastFront != 0 && Native.IsAppWindow(_lastFront) && !Native.IsIconic(_lastFront)) return AppCatalog.Describe(_lastFront);
        return AppCatalog.Windows().FirstOrDefault(w => !Native.IsIconic(w.Handle));
    }

    public WindowInfo? WindowOf(string app) => AppCatalog.WindowOf(app);
    public IReadOnlyList<WindowInfo> Windows() => [.. AppCatalog.Windows().Where(w => !Native.IsIconic(w.Handle))];

    /// <summary>Set by the app while its bar takes the mouse.</summary>
    public (int X, int Y)? LastPointer { get; set; }

    public (int X, int Y) Pointer()
    {
        Native.GetCursorPos(out var at);
        return IsOurs(Native.WindowFromPoint(at)) && LastPointer is { } before ? before : (at.X, at.Y);
    }

    /// <summary>
    /// Read from the menu itself, so nothing opens on the screen. An app that greys out its commands only
    /// when a menu opens gets the command anyway, and drops it.
    /// </summary>
    public IReadOnlyList<MenuCommand> Menus(WindowInfo window)
    {
        var all = new List<MenuCommand>();
        if (window.Handle != 0 && Native.GetMenu(window.Handle) is not 0 and var bar) Walk(bar, []);
        return all;

        void Walk(nint menu, string[] path)
        {
            for (var i = 0; i < Native.GetMenuItemCount(menu) && all.Count < 800 && path.Length < 5; i++)
            {
                var name = Native.MenuText(menu, i);
                if (name.Length == 0) continue;
                string[] full = [.. path, name];
                if (Native.GetSubMenu(menu, i) is not 0 and var inner) Walk(inner, full);
                // Not a system command, and not greyed out.
                else if (Native.GetMenuItemID(menu, i) is > 0 and < 0xF000 and var id) all.Add(new MenuCommand(full, id, (Native.GetMenuState(menu, (uint)i, 0x400) & 3) == 0));
            }
        }
    }

    private StepResult Choose(Step.Menu step, WindowInfo window)
    {
        // The window may have another menu by now.
        if (!Menus(window).Any(m => m.Id == step.Id && m.Path.SequenceEqual(step.Path))) return StepResult.Failed($"{step.Path[^1]} is no longer in the menu.");
        Activate(window.Handle);
        return Native.PostMessageW(window.Handle, 0x0111, (nint)step.Id, 0) ? StepResult.Done : StepResult.Failed($"{window.AppName} did not take that.");
    }
    public ScreenState Read(WindowInfo window)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return _reader.Read(AppCatalog.Describe(window.Handle) ?? window); }
            // A window that is just changing may lose a control while it is read.
            catch (COMException) when (attempt < 2) { Thread.Sleep(120); }
        }
    }

    public bool StartsProgram(WindowInfo window, string entry)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            var isKnown = false;
            // Each tab is one of these, and which of them is in front it does not say. All tabs of the window are looked at.
            foreach (var tab in shell.Windows())
            {
                if ((nint)(long)tab.HWND != window.Handle) continue;
                string folder = tab.Document.Folder.Self.Path;
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (!Path.GetFileName(file).Equals(entry, StringComparison.CurrentCultureIgnoreCase) && !Path.GetFileNameWithoutExtension(file).Equals(entry, StringComparison.CurrentCultureIgnoreCase)) continue;
                    if (Safety.IsProgram(file) && !Directory.Exists(file)) return true;
                    isKnown = true;
                }
            }
            return !isKnown;
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return true; }
    }

    // Folders and files --------------------------------------------------------------------

    public string? FolderOf(string? name, WindowInfo? front)
    {
        if (name is null) return (front is null ? null : Shown(front)) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Environment.SpecialFolder? known = Text.Normalized(name) switch
        {
            "desktop" => Environment.SpecialFolder.DesktopDirectory, "document" or "documents" => Environment.SpecialFolder.MyDocuments, "pictures" or "photos" => Environment.SpecialFolder.MyPictures,
            "music" => Environment.SpecialFolder.MyMusic, "videos" => Environment.SpecialFolder.MyVideos, _ => null,
        };
        if (known is { } one) return Environment.GetFolderPath(one);
        if (FileWords.Drive(name) is { } drive) return Directory.Exists(drive) ? drive : null;
        return Text.Normalized(name) is "download" or "downloads" ? Downloads() : null;
    }

    /// <summary>Windows knows where it is, also when the person has moved it.</summary>
    private static string Downloads()
    {
        try
        {
            dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            return shell.NameSpace("shell:Downloads").Self.Path;
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
    }

    /// <summary>The folder that a window of the file manager shows. With several tabs, the one its title names.</summary>
    private static string? Shown(WindowInfo window)
    {
        if (!Path.GetFileNameWithoutExtension(window.Exe).Equals("explorer", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            var all = new List<(string Name, string At)>();
            foreach (var tab in shell.Windows())
                if ((nint)(long)tab.HWND == window.Handle && Directory.Exists((string)tab.Document.Folder.Self.Path)) all.Add(((string)tab.LocationName, (string)tab.Document.Folder.Self.Path));
            return all.Count == 1 ? all[0].At : all.Where(a => window.Title.StartsWith(a.Name, StringComparison.CurrentCultureIgnoreCase)).Select(a => a.At).FirstOrDefault();
        }
        catch (Exception e) when (e is COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; }
    }

    /// <summary>A new tab beside the others, and the folder in it. Without typing its name into the address, which takes four steps.</summary>
    private static bool OpenTab(WindowInfo window, string at)
    {
        if (!Path.GetFileNameWithoutExtension(window.Exe).Equals("explorer", StringComparison.OrdinalIgnoreCase) || window.AppName == "Desktop") return false;
        try
        {
            dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            List<object> Tabs()
            {
                var all = new List<object>();
                foreach (var tab in shell.Windows())
                    if ((nint)(long)tab.HWND == window.Handle) all.Add(tab);
                return all;
            }
            var before = Tabs();
            if (before.Count == 0 || !Native.SendKeys(new KeyCombo(true, false, false, false, "t"))) return false;
            for (var i = 0; i < 50; i++)
            {
                Thread.Sleep(40);
                if (Tabs() is not { } now || now.Count <= before.Count) continue;
                dynamic made = now.FirstOrDefault(t => !before.Any(b => ReferenceEquals(b, t))) ?? now[^1];
                made.Navigate2(at);
                return true;
            }
        }
        catch (Exception e) when (e is COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return false;
    }

    private static StepResult Arrange(Step.Arrange arrange, WindowInfo window)
    {
        var column = arrange.By switch { "size" => "System.Size", "type" => "System.ItemTypeText", "date" => "System.DateModified", "date created" => "System.DateCreated", _ => "System.ItemNameDisplay" };
        try
        {
            dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            var shown = Shown(window);
            foreach (var tab in shell.Windows())
            {
                if ((nint)(long)tab.HWND != window.Handle || !string.Equals((string)tab.Document.Folder.Self.Path, shown, StringComparison.OrdinalIgnoreCase)) continue;
                // In groups of days, as Downloads comes, the biggest file is not the first one.
                if (!arrange.By.StartsWith("date", StringComparison.Ordinal) && (string)tab.Document.GroupBy != "System.Null") tab.Document.GroupBy = "System.Null";
                tab.Document.SortColumns = $"prop:{(arrange.IsDown ? "-" : "+")}{column};";
                return StepResult.Done;
            }
        }
        catch (Exception e) when (e is COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return StepResult.Failed("This window can't be sorted.");
    }

    /// <summary>A window that shows that folder already is used again, with the new thing picked in it.</summary>
    private static bool ShowIn(string at)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            foreach (var window in shell.Windows())
            {
                if (!string.Equals(((string)window.Document.Folder.Self.Path).TrimEnd('\\'), Path.GetDirectoryName(at)?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                var handle = (nint)(long)window.HWND;
                // One with several tabs may show another of them.
                if (AppCatalog.Describe(handle) is not { } known || !string.Equals(Shown(known)?.TrimEnd('\\'), Path.GetDirectoryName(at)?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || !Activate(handle)) continue;
                // It takes a moment until a new thing is in the list. Picked alone (4), in view (8), with the keyboard on it (16).
                for (var i = 0; i < 10; i++)
                {
                    if (window.Document.Folder.ParseName(Path.GetFileName(at)) is { } item) { window.Document.SelectItem(item, 1 | 4 | 8 | 16); break; }
                    Thread.Sleep(60);
                }
                return true;
            }
        }
        catch (Exception e) when (e is COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return false;
    }

    public string? FindFile(string name, bool isFolder, string? near)
    {
        var wanted = Key(name);
        if (wanted.Length == 0) return null;
        // In the list that is in front it is opened there, by a click.
        if (FrontWindow() is { } front && Shown(front) is { } shown && In(shown).Any()) return null;
        var places = new[] { near, FolderOf("desktop", null), FolderOf("documents", null), Downloads(), FolderOf("pictures", null) }.OfType<string>().Distinct().ToList();
        if (places.SelectMany(In).FirstOrDefault() is { } right) return right;
        // Then further down, level by level, for as long as nobody notices.
        var clock = Stopwatch.StartNew();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var level = new[] { FrontWindow() is { } window ? Shown(window) : null }.OfType<string>().Concat(places).SelectMany(Below).Append(home).ToList();
        for (var depth = 0; depth < 4 && level.Count > 0; depth++)
        {
            var next = new List<string>();
            foreach (var folder in level)
            {
                if (clock.ElapsedMilliseconds > 900) return null;
                if (In(folder).FirstOrDefault() is { } there) return there;
                next.AddRange(Below(folder).Where(f => Path.GetFileName(f) is var n && n[0] != '.' && n is not ("AppData" or "node_modules" or "bin" or "obj")));
            }
            level = next;
        }
        return null;

        IEnumerable<string> In(string folder) => Named(folder, wanted, isFolder);
    }

    public string? Exactly(string name, bool isFolder, string? folder, string? near)
    {
        var wanted = Key(name);
        if (wanted.Length == 0) return null;
        if (folder is not null) return Named(folder, wanted, isFolder).FirstOrDefault();
        return new[] { FrontWindow() is { } front ? Shown(front) : null, near is null ? null : Path.GetDirectoryName(near), near, FolderOf("desktop", null), FolderOf("documents", null), Downloads(), FolderOf("pictures", null) }
            .OfType<string>().Distinct().SelectMany(p => Named(p, wanted, isFolder)).FirstOrDefault();
    }

    /// <summary>"Packing list" and "packing-list" sound the same.</summary>
    private static string Key(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private static IEnumerable<string> Below(string folder) => Entries(folder, Directory.EnumerateDirectories);
    private static IEnumerable<string> Entries(string folder, Func<string, IEnumerable<string>> list)
    {
        try { return [.. list(folder).Take(2000)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<string> Named(string folder, string wanted, bool isFolder) =>
        (isFolder ? Below(folder) : Entries(folder, Directory.EnumerateFiles).Where(f => !Safety.IsProgram(f))).Where(p => Key(isFolder ? Path.GetFileName(p) : Path.GetFileNameWithoutExtension(p)) == wanted || Key(Path.GetFileName(p)) == wanted);

    /// <summary>
    /// Why this may not be moved or deleted; null when it may. The recycle bin takes only what is on a drive of this PC
    /// and not too big; anything else would be gone for good.
    /// </summary>
    private static string? Stays(string at, bool forBin)
    {
        var folder = Directory.Exists(at);
        if (!folder && !File.Exists(at)) return "It is not there any more.";
        var own = Path.TrimEndingDirectorySeparator(at);
        if (Path.GetDirectoryName(own) is null || Enum.GetValues<Environment.SpecialFolder>().Any(s => string.Equals(Environment.GetFolderPath(s), own, StringComparison.OrdinalIgnoreCase)) || string.Equals(Downloads(), own, StringComparison.OrdinalIgnoreCase))
            return "That folder belongs to Windows, so I left it.";
        if ((File.GetAttributes(own) & (FileAttributes.System | FileAttributes.ReparsePoint)) == (FileAttributes.System | FileAttributes.ReparsePoint) || own.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return "That belongs to Windows, so I left it.";
        if (!forBin) return null;
        if (Path.GetPathRoot(own) is not { Length: > 1 } root || root[1] != ':' || new DriveInfo(root).DriveType != DriveType.Fixed) return "There is no recycle bin for that drive, so I left it.";
        var (size, count, clock) = (0L, 0, Stopwatch.StartNew());
        foreach (var file in folder ? new DirectoryInfo(own).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }) : [new FileInfo(own)])
            if ((size += file.Length) > 2_000_000_000 || ++count > 20_000 || clock.ElapsedMilliseconds > 3000) return "That is a lot, and might not fit in the recycle bin. Please delete it yourself.";
        return null;
    }

    private static StepResult OnDisk(Step step, WindowInfo front)
    {
        try
        {
            switch (step)
            {
                case Step.MakeFile { IsFolder: true } folder:
                    if (File.Exists(folder.At)) return StepResult.Failed($"There is already a file called {Path.GetFileName(folder.At)}.");
                    Directory.CreateDirectory(folder.At);
                    return folder.Quiet ? StepResult.Done : Show(folder.At);
                case Step.MakeFile file:
                    if (File.Exists(file.At) || Directory.Exists(file.At)) return StepResult.Failed($"There is already a file called {Path.GetFileName(file.At)}. I left it as it is.");
                    using (var stream = new FileStream(file.At, FileMode.CreateNew)) stream.Write(System.Text.Encoding.UTF8.GetBytes(file.Text));
                    return file.Quiet ? StepResult.Done : file.Text.Length > 0 ? Open(file.At) : Show(file.At);
                case Step.WriteFile more:
                    var before = File.ReadAllText(more.At);
                    File.AppendAllText(more.At, (before.Length == 0 || before.EndsWith('\n') ? "" : Environment.NewLine) + more.Text);
                    return Open(more.At);
                case Step.DeleteFile gone:
                    if (Stays(gone.At, true) is { } why) return StepResult.Failed(why);
                    if (Directory.Exists(gone.At)) FileSystem.DeleteDirectory(gone.At, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    else FileSystem.DeleteFile(gone.At, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    return Directory.Exists(gone.At) || File.Exists(gone.At) ? StepResult.Failed($"Windows did not let go of {Path.GetFileName(gone.At)}. It may be open somewhere.") : StepResult.Done;
                case Step.MoveFile move:
                    if (!move.Copies && Stays(move.At, false) is { } not) return StepResult.Failed(not);
                    var isSame = string.Equals(move.At, move.To, StringComparison.OrdinalIgnoreCase);
                    if (isSame ? move.At == move.To : Directory.Exists(move.To) || File.Exists(move.To)) return StepResult.Failed($"There is already something called {Path.GetFileName(move.To)} there. I left both as they are.");
                    if (Directory.Exists(move.At) && !isSame && move.To.StartsWith(Path.TrimEndingDirectorySeparator(move.At) + '\\', StringComparison.OrdinalIgnoreCase)) return StepResult.Failed("A folder can't go into itself.");
                    if (Directory.Exists(move.At))
                    {
                        if (move.Copies) FileSystem.CopyDirectory(move.At, move.To);
                        else if (string.Equals(Path.GetPathRoot(move.At), Path.GetPathRoot(move.To), StringComparison.OrdinalIgnoreCase)) Directory.Move(move.At, move.To);
                        else FileSystem.MoveDirectory(move.At, move.To);
                    }
                    else if (move.Copies) File.Copy(move.At, move.To);
                    else File.Move(move.At, move.To);
                    return Show(move.To);
                case Step.OpenFile { InTab: true } tab when Directory.Exists(tab.At): return front is not null && OpenTab(front, tab.At) ? StepResult.Done : Open(tab.At);
                case Step.OpenFile open when Directory.Exists(open.At) || File.Exists(open.At) && !Safety.IsProgram(open.At): return Open(open.At);
                default: return StepResult.Failed("It is not there any more.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return StepResult.Failed("Windows did not allow that there."); }

        StepResult Show(string at) => Shown(front) is { } folder && string.Equals(folder.TrimEnd('\\'), Path.GetDirectoryName(at), StringComparison.OrdinalIgnoreCase) || ShowIn(at) || Start("explorer.exe", $"/select,\"{at}\"") ? StepResult.Done : StepResult.Failed("It is done, but Windows did not show it.");
        static StepResult Open(string at) => Start(at) ? StepResult.Done : StepResult.Failed("Windows did not open it.");
    }

    public bool IsSystemPromptShowing() =>
        Native.IsSecureDesktop() || Native.TopWindows().Where(w => Native.IsWindowVisible(w) && !Native.IsCloaked(w)).Any(w =>
        {
            Native.GetWindowThreadProcessId(w, out var process);
            return Safety.IsSystemPrompt(Native.ExeOf(process)) && !Native.BoundsOf(w).IsEmpty;
        });

    // Bringing a window to the front -------------------------------------------------

    public static bool Activate(nint window)
    {
        if (Native.IsIconic(window)) Native.ShowWindow(window, 9);
        if (Native.Root(Native.GetForegroundWindow()) == window)
        {
            // The one with the keyboard may still lie under another: up it goes, in its place and size. Its frame counts as new then:
            // a browser would not notice that it is seen again, and leave its page white.
            if (Native.TopWindows().TakeWhile(w => w != window).Any(w => Native.IsAppWindow(w) && !Native.IsIconic(w) && !Native.IsTopmost(w) && Native.GetWindow(w, 4) == 0))
                Native.SetWindowPos(window, 0, 0, 0, 0, 0, 0x0033);
            return true;
        }
        var left = LeavePanel();
        // More than once, as the person may touch another window in between.
        for (var i = 0; i < 24; i++)
        {
            if (i % 8 == 0) { Native.TakeTurn(); Native.SetForegroundWindow(window); }
            if (IsInFront(window) && (!left || Stays(window))) return true;
            Thread.Sleep(30);
        }
        // UI Automation may ask for it all the same.
        try { new CUIAutomation8().ElementFromHandle(window).SetFocus(); } catch (COMException) { }
        for (var i = 0; i < 10; i++)
        {
            if (IsInFront(window)) return true;
            Thread.Sleep(30);
        }
        return false;
    }

    /// <summary>
    /// The Start menu, search, quick settings, notifications and the task view keep the front for as long as they are open,
    /// whoever asks for it. Esc closes them, as it does for a person.
    /// </summary>
    private static bool LeavePanel()
    {
        var was = false;
        // The first Esc may only empty the search.
        for (var i = 0; i < 3 && IsPanel(Native.GetForegroundWindow()); i++)
        {
            was = true;
            Native.SendKeys(new KeyCombo(false, false, false, false, "escape"));
            for (var wait = 0; wait < 15 && IsPanel(Native.GetForegroundWindow()); wait++) Thread.Sleep(30);
        }
        return was;
    }

    /// <summary>A panel that closes gives the front back to the window before it, a moment later: then it is asked for again.</summary>
    private static bool Stays(nint window)
    {
        for (var i = 0; i < 14; i++)
        {
            Thread.Sleep(25);
            if (IsInFront(window)) continue;
            Native.TakeTurn();
            Native.SetForegroundWindow(window);
        }
        return IsInFront(window);
    }

    private static bool IsPanel(nint front)
    {
        if (front == 0) return false;
        front = Native.Root(front);
        if (Native.ClassOf(front) is "XamlExplorerHostIslandWindow" or "ControlCenterWindow" or "TopLevelWindowForOverflowXamlIsland") return true;
        if (Native.ClassOf(front) != "Windows.UI.Core.CoreWindow") return false;
        Native.GetWindowThreadProcessId(front, out var process);
        return Path.GetFileNameWithoutExtension(Native.ExeOf(process)).ToLowerInvariant() is "searchhost" or "searchapp" or "startmenuexperiencehost" or "shellexperiencehost" or "shellhost";
    }

    /// <summary>The window itself, or a menu or dialog of it.</summary>
    private static bool IsInFront(nint window)
    {
        var front = Native.GetForegroundWindow();
        if (front == 0) return false;
        if (Native.Root(front) == window) return true;
        for (var owner = Native.GetWindow(front, 4); owner != 0; owner = Native.GetWindow(owner, 4))
            if (Native.Root(owner) == window) return true;
        // Lists that drop down, as from the address bar of the file manager, may belong to nobody but the same thread.
        return !Native.IsAppWindow(front) && Native.ClassOf(front) is not ("Shell_TrayWnd" or "Progman" or "WorkerW") && Native.GetWindowThreadProcessId(front, out _) == Native.GetWindowThreadProcessId(window, out _);
    }

    // Steps ----------------------------------------------------------------------------

    public bool IsStill(Element element)
    {
        if (element.Handle is not Interop.UIAutomationClient.IUIAutomationElement live) return false;
        try
        {
            if (Text.OneLine((live.CurrentName ?? "").Trim(), 300) != element.Label || live.CurrentIsOffscreen != 0 || live.CurrentIsEnabled != 0 != element.Enabled) return false;
            var at = live.CurrentBoundingRectangle;
            return new Box(at.left, at.top, at.right - at.left, at.bottom - at.top) == element.Bounds;
        }
        catch (COMException) { return false; }
    }

    private (string? Name, long At) _browser;

    /// <summary>Looked up at most every few seconds.</summary>
    public string? LastBrowser()
    {
        if (_browser.At == 0 || Environment.TickCount64 - _browser.At > 5000) _browser = (Win.LastBrowser.Find(), Environment.TickCount64);
        return _browser.Name;
    }

    public bool HasPlayer => Player.IsThere;
    public bool IsPlaying => Player.IsPlaying;
    public bool CanSwitch(string radio) => Radios.Has(radio);

    public async Task<StepResult> PerformAsync(Step step, ScreenState screen, CancellationToken ct)
    {
        try { return await Task.Run(() => Perform(step, screen, ct), ct); }
        catch (COMException e)
        {
            Log.Write("step", $"{step.GetType().Name} {e.HResult:x8}");
            return StepResult.Failed("The app did not answer.");
        }
    }

    private StepResult Perform(Step step, ScreenState screen, CancellationToken ct)
    {
        var window = screen.Window;
        return step switch
        {
            Step.Click click => Click(click, window),
            Step.ClickPoint point => ClickAt(point.X, point.Y, window),
            Step.Menu menu => Choose(menu, window),
            Step.Type type => Type(type, window, ct),
            Step.Press press => Press(press.Keys, press.Times, window, ct),
            Step.Scroll scroll => Scroll(scroll, window, ct),
            Step.OpenApp open => Open(open.App),
            Step.OpenUrl { At: { } tab, In: { } browser } url => InTab(url, tab, browser, ct) is var into && (into.Ok || !url.OrNew) ? into : OpenUrl(url),
            Step.OpenUrl url => OpenUrl(url),
            Step.CloseWindow close => Close(close.App, window),
            Step.MakeFile or Step.OpenFile or Step.WriteFile or Step.DeleteFile or Step.MoveFile => OnDisk(step, window),
            Step.Arrange arrange => Arrange(arrange, window),
            Step.CloseTabs tabs => CloseTabs(tabs, ct),
            Step.CloseWindows many => CloseWindows(many.All, ct),
            Step.Place place => Place(place.Where, window),
            Step.Drag drag => Drag(drag, window, ct),
            Step.Choose choose => Choose(choose, window),
            Step.Edit edit => Edit(edit, window, ct),
            Step.Media media => Player.Do(media.Act, media.Amount, ct),
            Step.Pc pc => PcState.Do(pc.Act, pc.Amount),
            Step.Power power => PcState.Power(power.Act),
            Step.SetAlarm alarm => Alarms.Add(alarm.Due, alarm.Text, alarm.IsTimer),
            Step.CancelAlarms => Alarms.CancelAll(),
            Step.EmptyBin => PcState.EmptyBin(),
            Step.Radio radio => Radios.Set(radio.Kind, radio.On),
            Step.Point => StepResult.Done,
            _ => StepResult.Failed("I can't do that yet."),
        };
    }

    private static T? Pattern<T>(IUIAutomationElement element, int id) where T : class
    {
        try { return element.GetCurrentPattern(id) as T; }
        catch (COMException) { return null; }
    }

    /// <summary>
    /// A button that opens a dialog may answer only when the dialog is closed, so nobody waits for it.
    /// </summary>
    private static bool Within(Action act, int ms)
    {
        var task = Task.Run(act);
        try { return !task.Wait(ms) || task.IsCompletedSuccessfully; }
        catch (AggregateException e) when (e.InnerException is COMException or InvalidOperationException or UnauthorizedAccessException) { return false; }
    }

    private StepResult Click(Step.Click click, WindowInfo window)
    {
        var target = click.Element;
        if (target.Handle is not IUIAutomationElement element) return StepResult.Failed($"\u201C{target.Label}\u201D is no longer there.");
        // The tools of a drawing app: choosing one there only lights it up, and it may call itself chosen while another one is in use.
        if (click.ByMouse || target is { Role: "radio button", InPage: false }) return ClickAt(target.Bounds.CenterX, target.Bounds.CenterY, window);
        // Web pages and apps built on one listen to the mouse; a pattern there may only move a highlight.
        if (!target.InPage || target.Role is "button" or "link" or "check box")
        {
            var invoke = Pattern<IUIAutomationInvokePattern>(element, 10000);
            if (target.IsSwitch && Pattern<IUIAutomationTogglePattern>(element, 10015) is { } toggle && Within(toggle.Toggle, 1500)) return StepResult.Done;
            if (target.Role is "list item" or "data item" or "tree item" or "tab" or "radio button")
            {
                if (click.Opens && invoke is not null && Within(invoke.Invoke, 1500)) return StepResult.Done;
                if (Pattern<IUIAutomationSelectionItemPattern>(element, 10010) is { } select && Within(select.Select, 1500))
                {
                    // Files open on a double click, which selecting is not.
                    return click.Opens && target.Role is "list item" or "data item" && IsFileList(window) ? Press(new KeyCombo(false, false, false, false, "enter"), 1, window, default) : StepResult.Done;
                }
            }
            if (invoke is not null && Within(invoke.Invoke, 1500)) return StepResult.Done;
            if (Pattern<IUIAutomationExpandCollapsePattern>(element, 10005) is { } expand)
            {
                var isOpen = expand.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Expanded;
                if (Within(isOpen ? expand.Collapse : expand.Expand, 1500)) return StepResult.Done;
            }
        }
        if (target.IsField && Within(element.SetFocus, 1500) && !target.InPage) return StepResult.Done;
        return ClickAt(target.Bounds.CenterX, target.Bounds.CenterY, window);
    }

    /// <summary>While the person moves the mouse it is theirs; a second of rest is not asked for, only a moment.</summary>
    private static void WaitForHand()
    {
        Native.GetCursorPos(out var last);
        for (var i = 0; i < 40; i++)
        {
            Thread.Sleep(i == 0 ? 20 : 50);
            Native.GetCursorPos(out var now);
            if (now.X == last.X && now.Y == last.Y && (Native.GetAsyncKeyState(1) & 0x8000) == 0) return;
            last = now;
        }
    }

    private IDisposable? Clear(int x, int y) => IsOurs(Native.WindowFromPoint(new Native.Pt { X = x, Y = y })) ? StepAside?.Invoke() : null;

    private static bool IsFileList(WindowInfo window) => Native.ClassOf(window.Handle) is "CabinetWClass" or "#32770";

    private StepResult ClickAt(int x, int y, WindowInfo window)
    {
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        WaitForHand();
        using var aside = Clear(x, y);
        // Another window may lie over the place.
        var under = Native.Root(Native.WindowFromPoint(new Native.Pt { X = x, Y = y }));
        Native.GetWindowThreadProcessId(under, out var process);
        if (under != window.Handle && process != window.ProcessId)
            return StepResult.Failed("Another window covers that place.");
        Native.GetCursorPos(out var before);
        var clicked = Native.Click(x, y);
        Thread.Sleep(40);
        Native.SetCursorPos(before.X, before.Y);
        return clicked ? StepResult.Done : StepResult.Failed("Windows did not take the click.");
    }

    private StepResult Type(Step.Type type, WindowInfo window, CancellationToken ct)
    {
        if (Safety.IsForbiddenText(type.Text)) return StepResult.Failed("That is a command I never type.");
        var field = type.Into;
        if (field is { IsPassword: true } && !type.Empties) return StepResult.Failed("That is a password field. Please type it yourself.");
        var single = !type.Text.AsSpan().ContainsAny('\n', '\t');
        var clears = type.Replaces || string.IsNullOrEmpty(field?.Value);
        var refilled = false;
        if (field?.Handle is IUIAutomationElement element)
        {
            // An empty plain field takes its text without the keyboard. The focus comes first: some fields, like
            // the address bar of a new tab, put their own text back when they get it.
            if (!field.InPage && field.Role == "edit" && single && clears
                && Pattern<IUIAutomationValuePattern>(element, 10002) is { } value && value.CurrentIsReadOnly == 0)
            {
                Within(element.SetFocus, 800);
                if (Within(() => value.SetValue(type.Text), 1500) && value.CurrentValue == type.Text)
                {
                    if (!field.Focused) Thread.Sleep(60);
                    if (value.CurrentValue == type.Text) return StepResult.Done;
                }
                refilled = !string.IsNullOrEmpty(value.CurrentValue);
            }
            if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
            if (!Within(element.SetFocus, 1500) || (field.InPage && _reader.FocusedElement() is not { IsField: true }))
            {
                if (ClickAt(field.Bounds.CenterX, field.Bounds.CenterY, window) is { Ok: false } failed) return failed;
            }
            Thread.Sleep(80);
        }
        else if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");

        if (_reader.FocusedElement() is { IsPassword: true } && !type.Empties) return StepResult.Failed("That is a password field. Please type it yourself.");
        if (type.Empties)
        {
            if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
            Native.SendKeys(new KeyCombo(true, false, false, false, "a"));
            Thread.Sleep(40);
            Native.SendKeys(new KeyCombo(false, false, false, false, "delete"));
            Thread.Sleep(60);
            return field is { IsPassword: true } || string.IsNullOrWhiteSpace(_reader.FocusedText()) ? StepResult.Done : StepResult.Failed("The text did not go away there.");
        }
        if (refilled || (type.Replaces && !string.IsNullOrEmpty(field?.Value)))
        {
            Native.SendKeys(new KeyCombo(true, false, false, false, "a"));
            Thread.Sleep(60);
        }
        if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped typing.");
        if (Native.InsertText(window.Handle, type.Text)) return StepResult.Done;
        var before = _reader.FocusedText();
        // In pieces, so that nothing more is typed once another window comes to the front.
        foreach (var piece in type.Text.Chunk(40))
        {
            ct.ThrowIfCancellationRequested();
            if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped typing.");
            if (!Native.SendText(new string(piece))) return StepResult.Failed("Windows did not take the text.");
            Thread.Sleep(12);
        }
        return before is null || !IsGarbled(type.Text, type.Replaces || refilled ? "" : before) ? StepResult.Done : StepResult.Failed("The text came out wrong there. Undo it with Ctrl+Z, please.");
    }

    /// <summary>Some fields mix up what is typed fast. What cannot be read gets the benefit of the doubt.</summary>
    private bool IsGarbled(string typed, string before)
    {
        for (var wait = 0; ; wait++)
        {
            var isWrong = _reader.FocusedText() is { } now && Typing.IsGarbled(typed, before, now);
            if (!isWrong || wait == 8) return isWrong;
            Thread.Sleep(60);
        }
    }

    private static StepResult Press(KeyCombo keys, int times, WindowInfo window, CancellationToken ct)
    {
        // Windows takes these from a real keyboard only.
        if (keys is { Win: true, Ctrl: false, Alt: false, Shift: false, Key: "l" }) return Native.LockWorkStation() ? StepResult.Done : StepResult.Failed("Windows did not lock the PC.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        for (var i = 0; i < times; i++)
        {
            if (i > 0)
            {
                Thread.Sleep(70);
                ct.ThrowIfCancellationRequested();
                // A new window of the same app is fine: "open three windows".
                Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var front);
                if (front != window.ProcessId) return StepResult.Failed($"Another window came to the front, so I stopped after {i} of {times}.");
            }
            if (!Native.SendKeys(keys)) return StepResult.Failed($"There is no key for {keys.Display} on this keyboard.");
        }
        return StepResult.Done;
    }

    private StepResult Scroll(Step.Scroll scroll, WindowInfo window, CancellationToken ct)
    {
        var down = scroll.Direction == Direction.Down;
        if (_reader.ScrollerFor(window, scroll.At?.Bounds) is { } area && area.CurrentVerticallyScrollable != 0)
        {
            var before = area.CurrentVerticalScrollPercent;
            if ((down && before >= 99.9) || (!down && before is >= 0 and <= 0.1)) return StepResult.Failed(down ? "This is the end already." : "This is the top already.");
            if (scroll.Amount >= 20) area.SetScrollPercent(-1, down ? 100 : 0);
            else
            {
                // An amount is half a window. The pattern knows whole pages, so the share is worked out.
                var step = Math.Max(1, area.CurrentVerticalViewSize) / 2 * scroll.Amount;
                var room = 100 - Math.Min(99, area.CurrentVerticalViewSize);
                area.SetScrollPercent(-1, Math.Clamp(before + (down ? 1 : -1) * step * 100 / room, 0, 100));
            }
            Thread.Sleep(60);
            if (Math.Abs(area.CurrentVerticalScrollPercent - before) > 0.01) return StepResult.Done;
        }
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        var place = scroll.At?.Bounds ?? window.Bounds;
        using var aside = Clear(place.CenterX, place.CenterY);
        var under = Native.Root(Native.WindowFromPoint(new Native.Pt { X = place.CenterX, Y = place.CenterY }));
        if (under != window.Handle) return StepResult.Failed("Another window covers the place to scroll.");
        Native.GetCursorPos(out var mouse);
        Native.SetCursorPos(place.CenterX, place.CenterY);
        for (var i = 0; i < scroll.Amount * 3 && !ct.IsCancellationRequested; i++)
        {
            Native.Wheel(down ? -1 : 1);
            Thread.Sleep(18);
        }
        Native.SetCursorPos(mouse.X, mouse.Y);
        return StepResult.Done;
    }

    private static StepResult Open(AppRef app)
    {
        if (app.Id.StartsWith(WindowsPlaces.WindowPrefix, StringComparison.Ordinal))
            return Activate(nint.Parse(app.Id[WindowsPlaces.WindowPrefix.Length..], System.Globalization.CultureInfo.InvariantCulture)) ? StepResult.Done : StepResult.Failed($"Windows did not bring {app.Name} to the front.");
        if (app.Id.StartsWith("ms-settings:", StringComparison.Ordinal)) return Start(app.Id) ? StepResult.Done : StepResult.Failed("Windows did not open that page of its settings.");
        if (!app.Id.StartsWith("shell:", StringComparison.Ordinal) && AppCatalog.WindowOf(app.Name) is { } open)
            return Activate(open.Handle) ? StepResult.Done : StepResult.Failed($"{app.Name} is open, but Windows did not bring it to the front.");
        // Explorer starts it, as a click in the Start menu would.
        var target = app.Id.StartsWith("shell:", StringComparison.Ordinal) ? app.Id : @"shell:AppsFolder\" + app.Id;
        if (app.Id == "notepad.exe") target = app.Id;
        if (app.Id is [_, ':', '\\'])
        {
            if (!Directory.Exists(app.Id)) return StepResult.Failed($"There is no drive {app.Id[0]} on this PC.");
            target = app.Id;
        }
        return Start(target) ? StepResult.Done : StepResult.Failed($"Windows could not start {app.Name}.");
    }

    private static bool Start(string target, string? arguments = null)
    {
        try
        {
            if (LeavePanel()) Thread.Sleep(200);
            Native.TakeTurn();
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = arguments ?? "" });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { return false; }
    }

    private static readonly Dictionary<string, string> BrowserExes = new()
    {
        ["chrome"] = "chrome.exe", ["edge"] = "msedge.exe", ["firefox"] = "firefox.exe", ["brave"] = "brave.exe", ["opera"] = "opera.exe", ["vivaldi"] = "vivaldi.exe",
    };

    private static StepResult OpenUrl(Step.OpenUrl step)
    {
        if (Urls.Validate(step.Url) is not { } url) return StepResult.Failed("That is no web address.");
        if (step.Browser is { } name)
            // The browser that was named, or none: a page of work in the wrong one may be signed in as somebody else.
            return BrowserExes.TryGetValue(name, out var exe) && Start(exe, url) ? StepResult.Done : StepResult.Failed($"I don't find {char.ToUpperInvariant(name[0]) + name[1..]} on this PC, so I opened nothing.");
        return Start(url) ? StepResult.Done : StepResult.Failed("Windows could not open the address.");
    }

    /// <summary>Into a tab that is there: to the tab, to its address bar, and only then the address.</summary>
    private StepResult InTab(Step.OpenUrl step, Element tab, WindowInfo window, CancellationToken ct)
    {
        if (Urls.Validate(step.Url) is not { } url) return StepResult.Failed("That is no web address.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        bool IsUp() => Read(window).Items.Any(i => i.RuntimeId == tab.RuntimeId && i.Selected);
        if (!IsUp() && (!Click(new Step.Click(tab), window).Ok || !Until(IsUp, 1500, ct))) return StepResult.Failed($"The tab \u201C{tab.Label}\u201D did not come to the front.");
        if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
        Native.SendKeys(new KeyCombo(true, false, false, false, "l"));
        if (!Until(() => Read(window).Focused is { IsField: true, InPage: false }, 1500, ct) || !IsInFront(window.Handle)) return StepResult.Failed($"I could not get to the address bar of {window.AppName}.");
        if (!Native.SendText(url)) return StepResult.Failed("Windows did not take the text.");
        Thread.Sleep(60);
        // What a browser adds by itself to an address it knows is not wanted.
        Native.SendKeys(new KeyCombo(false, false, false, false, "delete"));
        Native.SendKeys(new KeyCombo(false, false, false, false, "enter"));
        return StepResult.Done;
    }

    private static StepResult Close(string app, WindowInfo window)
    {
        var target = Text.Normalized(window.AppName) == Text.Normalized(app) ? window : AppCatalog.WindowOf(app);
        if (target is null) return StepResult.Failed($"{app} is not open.");
        // As a click on its X would: the app may still ask to save.
        return Native.PostMessageW(target.Handle, 0x0010, 0, 0) ? StepResult.Done : StepResult.Failed($"{app} did not take that.");
    }

    private static bool IsGone(nint window) => !Native.IsWindow(window) || !Native.IsWindowVisible(window);

    private static bool Until(Func<bool> isSo, int ms, CancellationToken ct)
    {
        for (var waited = 0; waited < ms; waited += 40)
        {
            if (isSo()) return true;
            ct.ThrowIfCancellationRequested();
            Thread.Sleep(40);
        }
        return isSo();
    }

    /// <summary>The browser's own "Close all tabs?": the person has said so already.</summary>
    private static readonly Regex Agrees = new(@"^(?:close (?:all|tabs|all tabs|window)|(?:alle )?tabs schließen|alle schließen|fermer (?:tout|les onglets)|cerrar (?:todo|pestañas)|सभी बंद करें)$", RegexOptions.IgnoreCase);

    private StepResult CloseWindows(IReadOnlyList<WindowInfo> all, CancellationToken ct)
    {
        foreach (var one in all) Native.PostMessageW(one.Handle, 0x0010, 0, 0);
        if (Until(() => all.All(w => IsGone(w.Handle)), 700, ct)) return StepResult.Done;
        foreach (var one in all.Where(w => !IsGone(w.Handle)))
            if (Read(one).Controls.FirstOrDefault(c => c is { Role: "button", InPage: false } && Agrees.IsMatch(c.Label.Trim())) is { } agree) Click(new Step.Click(agree), one);
        if (Until(() => all.All(w => IsGone(w.Handle)), 2500, ct)) return StepResult.Done;
        var asks = all.Where(w => !IsGone(w.Handle)).Select(w => w.AppName).Distinct().ToList();
        return StepResult.Failed($"{string.Join(" and ", asks)} asks something first, most likely about work that is not saved.");
    }

    private StepResult CloseTabs(Step.CloseTabs step, CancellationToken ct)
    {
        var window = step.Of;
        var isBrowser = Keymap.Default.IsBrowser(window.Exe);
        if (step.IsAll && isBrowser) return CloseWindows([window], ct);
        if (Keymap.Default.Find(window.Exe, "close_tab") is not { } keys) return StepResult.Failed($"{window.AppName} has no tabs that I know of.");
        List<Element> Tabs() => [.. Read(window).Items.Where(i => i is { Role: "tab", InPage: false })];
        static bool Says(Element tab, string words) => Urls.NamesOf(words).Any(n => TabWords.Says(tab.Label, n));

        var tabs = Tabs();
        var (stays, front) = (step.ButThis ? tabs.FirstOrDefault(t => t.Selected) : null, tabs.FirstOrDefault(t => t.Selected));
        if (tabs.Count == 0 || (step.ButThis && stays is null)) return StepResult.Failed($"I see no tabs in {window.AppName}.");
        var those = step.Only is { } only ? tabs.Where(t => t.RuntimeId == only.RuntimeId).ToList() : tabs.Where(t => t.RuntimeId != stays?.RuntimeId && (step.About is null || Says(t, step.About)) && (step.Except is null || !Says(t, step.Except))).ToList();
        if (step.Except is { } kept && those.Count == tabs.Count) return StepResult.Failed($"I see no tab called \u201C{kept}\u201D, so I closed none.");
        if (those.Count == 0) return step.About is { } about ? StepResult.Failed($"I see no tab called \u201C{about}\u201D.") : StepResult.Done;
        if (those.Count == tabs.Count && isBrowser) return CloseWindows([window], ct);
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        foreach (var tab in those)
        {
            ct.ThrowIfCancellationRequested();
            var left = Tabs();
            if (left.FirstOrDefault(t => t.RuntimeId == tab.RuntimeId) is not { } now) continue;
            bool HasGone() => IsGone(window.Handle) || Tabs().All(t => t.RuntimeId != tab.RuntimeId);
            // By its own X, so that what the person looks at stays in front.
            if (!now.Selected && CloserOf(now) is { } closer && Within(closer.Invoke, 1500) && Until(HasGone, 1200, ct)) continue;
            if (!now.Selected && (!Click(new Step.Click(now), window).Ok || !Until(() => Tabs().Any(t => t.RuntimeId == tab.RuntimeId && t.Selected), 1200, ct))) return StepResult.Failed($"The tab \u201C{tab.Label}\u201D did not come to the front, so I stopped there.");
            // Never into another window: a person may have clicked there meanwhile.
            if (Native.GetForegroundWindow() != window.Handle) return StepResult.Failed("Another window came to the front, so I stopped.");
            Native.SendKeys(keys);
            if (!Until(HasGone, 2000, ct)) return StepResult.Failed($"{window.AppName} asks something about \u201C{tab.Label}\u201D first.");
        }
        if (front is not null && Tabs().FirstOrDefault(t => t.RuntimeId == front.RuntimeId) is { Selected: false } back) Click(new Step.Click(back), window);
        return StepResult.Done;
    }

    /// <summary>The small X on a tab. A narrow one in the background has none.</summary>
    private static IUIAutomationInvokePattern? CloserOf(Element tab)
    {
        try
        {
            if (tab.Handle is not IUIAutomationElement element) return null;
            var buttons = element.FindAll(TreeScope.TreeScope_Descendants, new CUIAutomation8().CreatePropertyCondition(30003, 50000));
            return buttons.Length == 1 ? Pattern<IUIAutomationInvokePattern>(buttons.GetElement(0), 10000) : null;
        }
        catch (COMException) { return null; }
    }

    /// <summary>How a window was before Tasklark moved it.</summary>
    private readonly Dictionary<nint, (Native.Rect Outer, bool Maximized)> _placed = [];

    private StepResult Place(WindowPlace where, WindowInfo window)
    {
        var isMaximized = ((long)Native.GetWindowLongPtrW(window.Handle, -16) & 0x01000000) != 0;
        if (where == WindowPlace.Restore)
        {
            if (!_placed.Remove(window.Handle, out var before)) { Native.ShowWindow(window.Handle, 9); return StepResult.Done; }
            Native.ShowWindow(window.Handle, before.Maximized ? 3 : 9);
            if (!before.Maximized) Native.SetWindowPos(window.Handle, 0, before.Outer.Left, before.Outer.Top, before.Outer.Right - before.Outer.Left, before.Outer.Bottom - before.Outer.Top, 0x0014);
            return StepResult.Done;
        }
        if (!_placed.ContainsKey(window.Handle) && Native.GetWindowRect(window.Handle, out var now)) _placed[window.Handle] = (now, isMaximized);
        if (where is WindowPlace.Maximize or WindowPlace.Minimize) { Native.ShowWindow(window.Handle, where == WindowPlace.Maximize ? 3 : 6); return StepResult.Done; }

        var size = Native.BoundsOf(window.Handle);
        Native.ShowWindow(window.Handle, 9);
        var screen = System.Windows.Forms.Screen.FromHandle(window.Handle);
        var area = screen.WorkingArea;
        if (where == WindowPlace.OtherScreen)
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens.Length < 2) return StepResult.Failed("There is only one screen.");
            var next = screens[(Array.FindIndex(screens, s => s.DeviceName == screen.DeviceName) + 1) % screens.Length].WorkingArea;
            if (!Move(window.Handle, Centered(new Box(0, 0, Math.Min(size.Width, next.Width), Math.Min(size.Height, next.Height)), next))) return StepResult.Failed("The window can't be moved.");
            if (isMaximized) Native.ShowWindow(window.Handle, 3);
            return StepResult.Done;
        }
        return Move(window.Handle, BoxFor(where, size, area)) ? StepResult.Done : StepResult.Failed("The window can't be moved.");
    }

    /// <summary>Halves and quarters of the screen, or the window's own size a fifth smaller or larger.</summary>
    private static Box BoxFor(WindowPlace where, Box size, Rectangle area)
    {
        var name = where.ToString();
        if (where is WindowPlace.HalfWidth or WindowPlace.Narrower or WindowPlace.Wider or WindowPlace.Shorter or WindowPlace.Taller or WindowPlace.Smaller or WindowPlace.Bigger)
        {
            var width = where switch { WindowPlace.HalfWidth => size.Width / 2, WindowPlace.Narrower or WindowPlace.Smaller => size.Width * 4 / 5, WindowPlace.Wider or WindowPlace.Bigger => size.Width * 5 / 4, _ => size.Width };
            var height = where switch { WindowPlace.Shorter or WindowPlace.Smaller => size.Height * 4 / 5, WindowPlace.Taller or WindowPlace.Bigger => size.Height * 5 / 4, _ => size.Height };
            (width, height) = (Math.Clamp(width, 200, area.Width), Math.Clamp(height, 150, area.Height));
            return new Box(Math.Clamp(size.X, area.Left, area.Right - width), Math.Clamp(size.Y, area.Top, area.Bottom - height), width, height);
        }
        if (where == WindowPlace.Center) return Centered(size, area);
        bool left = name.Contains("Left"), right = name.Contains("Right"), top = name.Contains("Top"), bottom = name.Contains("Bottom");
        int w = left || right ? area.Width / 2 : area.Width, h = top || bottom ? area.Height / 2 : area.Height;
        return new Box(right ? area.Right - w : area.X, bottom ? area.Bottom - h : area.Y, w, h);
    }

    private static bool Move(nint window, Box box)
    {
        // The frame has an invisible border that the asked size does not include.
        Native.GetWindowRect(window, out var outer);
        var seen = Native.BoundsOf(window);
        return Native.SetWindowPos(window, 0, box.X - (seen.X - outer.Left), box.Y - (seen.Y - outer.Top),
            box.Width + (outer.Right - outer.Left - seen.Width), box.Height + (outer.Bottom - outer.Top - seen.Height), 0x0014);
    }

    private static Box Centered(Box size, Rectangle area) =>
        new(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);

    public string? TextOf(Element field)
    {
        const int most = 100_000;
        if (field.IsPassword || field.Handle is not IUIAutomationElement element) return field.Value;
        try { return (Pattern<IUIAutomationTextPattern>(element, 10014)?.DocumentRange.GetText(most) ?? Pattern<IUIAutomationValuePattern>(element, 10002)?.CurrentValue) is { Length: < most } text ? text : field.Value; }
        catch (COMException) { return field.Value; }
    }

    /// <summary>The words are found and marked by way of Windows, then typed over, so that the app can take it back.</summary>
    private StepResult Edit(Step.Edit edit, WindowInfo window, CancellationToken ct)
    {
        if (edit.In.IsPassword || edit.In.Handle is not IUIAutomationElement element) return StepResult.Failed("I can't change the text there.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        Within(element.SetFocus, 800);
        Thread.Sleep(40);
        if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
        if (edit.Old.Length == 0)
        {
            Native.SendKeys(new KeyCombo(true, false, false, false, edit.AtStart ? "home" : "end"));
            Thread.Sleep(40);
            return Native.SendText(edit.New) ? StepResult.Done : StepResult.Failed("Windows did not take the text.");
        }
        if (Pattern<IUIAutomationTextPattern>(element, 10014) is not { } text) return StepResult.Failed("That app doesn't let me mark words in its text.");
        var places = new List<IUIAutomationTextRange>();
        for (var rest = text.DocumentRange; places.Count < 100 && rest.FindText(edit.Old, 0, 1) is { } found;)
        {
            var around = found.Clone();
            around.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, TextUnit.TextUnit_Character, -1);
            around.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, TextUnit.TextUnit_Character, 1);
            if (EditWords.Has(around.GetText(edit.Old.Length + 4), edit.Old) || edit.Last is not null) places.Add(found);
            rest.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, found, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
            if (rest.CompareEndpoints(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, rest, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End) >= 0) break;
        }
        if (places.Count == 0) return StepResult.Failed($"I don't find \u201C{Text.OneLine(edit.Old, 60)}\u201D in the text.");
        if (edit.Last is { } last) places = [last ? places[^1] : places[0]];
        // From the end, so that the places before stay where they are.
        for (var i = places.Count - 1; i >= 0; i--)
        {
            ct.ThrowIfCancellationRequested();
            places[i].Select();
            Thread.Sleep(40);
            if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
            if (!(edit.Keys is { } keys ? Native.SendKeys(keys) : edit.New.Length == 0 ? Native.SendKeys(new KeyCombo(false, false, false, false, "delete")) : Native.SendText(edit.New))) return StepResult.Failed("Windows did not take the text.");
            Thread.Sleep(40);
        }
        return StepResult.Done;
    }

    private StepResult Choose(Step.Choose choose, WindowInfo window)
    {
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        for (var i = 0; i < choose.Elements.Count; i++)
        {
            var one = choose.Elements[i];
            if (one.Handle is not IUIAutomationElement element || Pattern<IUIAutomationSelectionItemPattern>(element, 10010) is not { } row) return StepResult.Failed($"\u201C{one.Label}\u201D can't be picked that way. Click it.");
            // The keyboard goes with it, so that a cut or a copy is about these.
            if (i == 0) Within(element.SetFocus, 800);
            if (!Within(i == 0 ? row.Select : row.AddToSelection, 1500)) return StepResult.Failed(i == 0 ? $"\u201C{one.Label}\u201D did not take it." : "Only one can be picked at a time here.");
        }
        return StepResult.Done;
    }

    private StepResult Drag(Step.Drag drag, WindowInfo window, CancellationToken ct)
    {
        var box = drag.On.Bounds.Intersect(window.Bounds);
        if (box.IsEmpty) return StepResult.Failed("That area is not in view.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        using var aside = StepAside?.Invoke();
        Native.GetCursorPos(out var before);
        try
        {
            foreach (var line in drag.Lines)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
                (int X, int Y) At((double X, double Y) p) => (box.X + (int)(p.X * (box.Width - 1)), box.Y + (int)(p.Y * (box.Height - 1)));
                var at = At(line[0]);
                Native.MoveTo(at.X, at.Y);
                Thread.Sleep(12);
                Native.MouseDown();
                try
                {
                    Thread.Sleep(8);
                    foreach (var point in line.Skip(1))
                    {
                        var (x, y) = At(point);
                        // On the way too: an app that smooths what it gets would cut the corners of a long jump.
                        var parts = Math.Clamp((int)Math.Ceiling(Math.Max(Math.Abs(x - at.X), Math.Abs(y - at.Y)) / 40.0), 1, 12);
                        for (var i = 1; i <= parts; i++)
                        {
                            Native.MoveTo(at.X + (x - at.X) * i / parts, at.Y + (y - at.Y) * i / parts);
                            Thread.Sleep(4);
                        }
                        at = (x, y);
                    }
                    Thread.Sleep(8);
                }
                finally { Native.MouseUp(); }
                Thread.Sleep(12);
            }
        }
        finally { Native.SetCursorPos(before.X, before.Y); }
        return StepResult.Done;
    }

    // Afterwards -------------------------------------------------------------------------

    public async Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct)
    {
        // No window has to come to rest for that.
        if (step is Step.Media or Step.Pc) return FrontWindow();
        // Time for the app to take the key, and for a game to move its pieces.
        if (step is Step.Press { Flows: true }) { await Task.Delay(140, ct); return FrontWindow(); }
        if (step is Step.Type { Empties: false } or Step.Click { Flows: true })
        {
            var shows = await ShowsAsync(step, ct);
            if (shows && step is Step.Type { Flows: true } or Step.Click && FrontWindow() is { } there && there.Handle == before.Handle) return there;
        }
        // The tab is there when that step ends, and its files can come while the next one opens.
        if (step is Step.OpenFile { InTab: true }) { await Task.Delay(140, ct); return FrontWindow(); }
        var opens = step is Step.OpenApp or Step.OpenUrl or Step.OpenFile or Step.MakeFile or Step.MoveFile;
        var clock = Stopwatch.StartNew();
        await Task.Delay(step is Step.Scroll or Step.Press ? 90 : 160, ct);
        if (step is Step.OpenApp { App: { } app })
        {
            // Until its window is there; big apps take their time.
            while (clock.ElapsedMilliseconds < 12000)
            {
                var front = AppCatalog.Describe(Native.Root(Native.GetForegroundWindow()));
                if (front is not null && !IsOurs(front.Handle) && (front.Handle != before.Handle || Text.HasPhrase(front.AppName, app.Name)) && Native.IsAppWindow(front.Handle)) break;
                if (AppCatalog.WindowOf(app.Name) is { } window && clock.ElapsedMilliseconds > 1500) { Activate(window.Handle); break; }
                await Task.Delay(120, ct);
            }
        }
        // A page may open in a browser that stays behind the window in front.
        while (step is Step.OpenUrl && clock.ElapsedMilliseconds < 5000 && !(FrontWindow() is { } front && Urls.BrowserOf(front.Exe) is not null))
        {
            if (clock.ElapsedMilliseconds > 900 && AppCatalog.Windows().FirstOrDefault(w => Urls.BrowserOf(w.Exe) is { } name && name == (((Step.OpenUrl)step).Browser ?? name)) is { } browser && Activate(browser.Handle)) break;
            await Task.Delay(120, ct);
        }
        // The page from before stays until the new one answers, and an empty tab keeps its name for as long.
        while (step is Step.OpenUrl && FrontWindow() is { } front && (clock.ElapsedMilliseconds < 1500 && front.Handle == before.Handle && front.Title == before.Title || clock.ElapsedMilliseconds < 2500 && Urls.IsEmptyTab(front.Title))) await Task.Delay(60, ct);
        if (step is Step.OpenUrl { IsAwaited: true }) return FrontWindow();
        // Two pictures alike in a row: nothing moves any more.
        var limit = opens ? 6000 : 2200;
        (nint Window, int[] Cells) last = default;
        var (same, size, still, hasStood) = (0, -1, 0, false);
        var start = clock.ElapsedMilliseconds;
        while (clock.ElapsedMilliseconds - start < limit && same < 2)
        {
            var front = FrontWindow();
            (nint Window, int[] Cells) now = front is null ? default : (front.Handle, Looks(front.Handle));
            same = front is not null && now.Window == last.Window && IsAlike(now.Cells, last.Cells) ? same + 1 : 0;
            hasStood |= same > 0;
            // A video never stands still, and nobody waits for that.
            if (!opens && !hasStood && clock.ElapsedMilliseconds - start > 500 && front?.Handle == before.Handle && front.Title == before.Title && IsPlaying) break;
            last = now;
            if (step is Step.OpenUrl && front is not null)
            {
                // A page that is still empty stands still too, and one with a video on it never does: that is there once it has stopped to grow.
                var page = Read(front).Items.Count(i => i.InPage);
                still = page >= 12 && Math.Abs(page - size) <= 2 ? still + 1 : 0;
                size = page;
                if (page < 3) same = 0;
                if (still >= 3) break;
            }
            await Task.Delay(opens ? 140 : 80, ct);
        }
        return FrontWindow();
    }

    /// <summary>
    /// Whether what a step did can be read in its field or box by now. Before that the next step must not begin: letters
    /// still on their way would land in the next field. False for one that shows something else, such as a number it writes in its own way.
    /// </summary>
    private async Task<bool> ShowsAsync(Step step, CancellationToken ct)
    {
        // Nobody can tell whether it is the old text or the new one.
        if (step is Step.Type { Into: var into } same && Has(into?.Value, same.Text)) return false;
        string? last = null;
        // A slow page takes its letters one by one: as long as more come in, they are waited for.
        for (var (i, still) = (0, 0); i < 150 && still < 10; i++)
        {
            await Task.Delay(30, ct);
            if (step is Step.Type type)
            {
                if (_reader.FocusedText() is not { } now) return false;
                if (Has(now, type.Text)) return true;
                still = now == last ? still + 1 : 0;
                last = now;
            }
            else
            {
                if (step is Step.Click { Element: { On: { } on, Handle: IUIAutomationElement box } } && Pattern<IUIAutomationTogglePattern>(box, 10015) is { } toggle && IsOn(toggle) == !on) return true;
                still++;
            }
        }
        return false;

        static bool Has(string? text, string typed) => Text.OneLine(text, 20_000).Contains(Text.OneLine(typed, 20_000), StringComparison.Ordinal);
        static bool? IsOn(IUIAutomationTogglePattern toggle)
        {
            try { return toggle.CurrentToggleState == ToggleState.ToggleState_On; }
            catch (COMException) { return null; }
        }
    }

    /// <summary>Some apps never stand quite still: a small picture that moves is no reason to wait.</summary>
    private static bool IsAlike(int[] now, int[] before) => now.Length == before.Length && now.Zip(before).Count(p => p.First != p.Second) <= now.Length / 100;

    /// <summary>A window's looks in a few colours. A blinking cursor is too small to count.</summary>
    private static int[] Looks(nint window)
    {
        using var picture = Capture(window);
        if (picture is null) return [];
        using var small = new Bitmap(48, 32, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(picture, 0, 0, 48, 32);
        }
        var cells = new int[48 * 32];
        for (var y = 0; y < 32; y++)
            for (var x = 0; x < 48; x++)
            {
                var c = small.GetPixel(x, y);
                cells[y * 48 + x] = (c.R >> 4) << 8 | (c.G >> 4) << 4 | c.B >> 4;
            }
        return cells;
    }

    private static Bitmap? Capture(nint window)
    {
        if (!Native.GetWindowRect(window, out var r) || r.Right <= r.Left || r.Bottom <= r.Top) return null;
        var bitmap = new Bitmap(r.Right - r.Left, r.Bottom - r.Top, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(bitmap);
        var dc = g.GetHdc();
        // 2: also what the graphics card draws, as in browsers.
        try { Native.PrintWindow(window, dc, 2); }
        finally { g.ReleaseHdc(dc); }
        return bitmap;
    }

    public byte[]? Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks = null)
    {
        using var all = Capture(window.Handle);
        if (all is null) return null;
        // Around what shows Windows keeps a border that nobody sees. Without it a place on the picture is a place in the window.
        Native.GetWindowRect(window.Handle, out var origin);
        var shown = new Box(0, 0, all.Width, all.Height).Intersect(Native.BoundsOf(window.Handle) is var b ? new Box(b.X - origin.Left, b.Y - origin.Top, b.Width, b.Height) : default);
        using var full = shown.IsEmpty ? all : all.Clone(new Rectangle(shown.X, shown.Y, shown.Width, shown.Height), all.PixelFormat);
        (origin.Left, origin.Top) = (origin.Left + shown.X, origin.Top + shown.Y);
        if (marks is { Count: > 0 })
        {
            using var g = Graphics.FromImage(full);
            using var font = new Font("Segoe UI", Math.Max(9, full.Width / 160f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var pen = new Pen(Color.FromArgb(200, 214, 40, 90));
            foreach (var mark in marks)
            {
                var place = new Rectangle(mark.Bounds.X - origin.Left, mark.Bounds.Y - origin.Top, mark.Bounds.Width, mark.Bounds.Height);
                var size = g.MeasureString(mark.Name, font);
                g.DrawRectangle(pen, place);
                g.FillRectangle(Brushes.Black, place.X, place.Y, size.Width, size.Height);
                g.DrawString(mark.Name, font, Brushes.White, place.X, place.Y);
            }
        }
        var scale = Math.Min(1.0, (double)maxWidth / full.Width);
        using var scaled = new Bitmap(full, Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
        using var stream = new MemoryStream();
        scaled.Save(stream, ImageFormat.Jpeg);
        return stream.ToArray();
    }

    /// <summary>The text on the picture of the window, read by Windows itself, on this PC.</summary>
    public async Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window)
    {
        using var picture = Capture(window.Handle);
        if (picture is null) return [];
        var engine = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));
        if (engine is null || picture.Width > OcrEngine.MaxImageDimension || picture.Height > OcrEngine.MaxImageDimension) return [];
        Native.GetWindowRect(window.Handle, out var origin);
        var data = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var bytes = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        picture.UnlockBits(data);
        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, picture.Width, picture.Height, BitmapAlphaMode.Ignore);
        bitmap.CopyFromBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes));
        var result = await engine.RecognizeAsync(bitmap);
        var lines = new List<TextLine>();
        foreach (var line in result.Lines)
        {
            // Two buttons side by side come as one line: a wide gap parts them.
            var group = new List<OcrWord>();
            void Flush()
            {
                if (group.Count == 0) return;
                double left = group.Min(w => w.BoundingRect.Left), top = group.Min(w => w.BoundingRect.Top);
                double right = group.Max(w => w.BoundingRect.Right), bottom = group.Max(w => w.BoundingRect.Bottom);
                lines.Add(new TextLine(string.Join(' ', group.Select(w => w.Text)), new Box(origin.Left + (int)left, origin.Top + (int)top, (int)(right - left), (int)(bottom - top))));
                group.Clear();
            }
            foreach (var word in line.Words)
            {
                if (group.Count > 0 && word.BoundingRect.Left - group[^1].BoundingRect.Right > word.BoundingRect.Height * 1.2) Flush();
                group.Add(word);
            }
            Flush();
        }
        return lines;
    }
}
