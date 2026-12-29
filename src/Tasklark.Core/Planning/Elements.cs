namespace Tasklark;

public readonly record struct Box(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
    public bool IsEmpty => Width < 1 || Height < 1;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
    public bool Contains(Box other) => other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    public Box Intersect(Box other)
    {
        int left = Math.Max(X, other.X), top = Math.Max(Y, other.Y);
        int right = Math.Min(Right, other.Right), bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? default : new Box(left, top, right - left, bottom - top);
    }
}

/// <summary>One thing in a window: a control, or a text when `Role` is "text".</summary>
public sealed record Element(string Role, string Label)
{
    public Box Bounds { get; init; }
    public bool Enabled { get; init; } = true;
    /// <summary>What is in a field, or chosen in a list. Never the content of a password field.</summary>
    public string? Value { get; init; }
    /// <summary>For something that can be on or off.</summary>
    public bool? On { get; init; }
    public bool Selected { get; init; }
    public bool Focused { get; init; }
    public bool IsPassword { get; init; }
    public bool IsReadOnly { get; init; }
    /// <summary>Part of a web page, in a browser or an app built like one.</summary>
    public bool InPage { get; init; }
    /// <summary>What the open dialog around it says.</summary>
    public string? Dialog { get; init; }
    /// <summary>Which one of several with this name: the row it stands in.</summary>
    public string? Row { get; init; }
    /// <summary>The live object behind it, for the reader that made it.</summary>
    public object? Handle { get; init; }
    /// <summary>Stays the same for as long as the control is there; empty in made-up screens.</summary>
    public string RuntimeId { get; init; } = "";

    public bool IsText => Role == "text";
    public bool IsField => Role is "edit" or "document" or "combo box" && !IsReadOnly;
    public bool IsSwitch => On is not null && Role is not "radio button";
    public string ShownName => Row is null ? Label : $"{Label} ({Row})";
}

public sealed record WindowInfo(nint Handle, int ProcessId, string Title, string Exe, string AppName)
{
    public Box Bounds { get; init; }
    /// <summary>Runs as administrator while Tasklark does not: Windows lets nobody else click there.</summary>
    public bool IsElevated { get; init; }
}

/// <summary>What a window shows, from top to bottom.</summary>
public sealed record ScreenState(WindowInfo Window, IReadOnlyList<Element> Items)
{
    /// <summary>There was more than Tasklark read.</summary>
    public bool Partial { get; init; }
    /// <summary>A list or page in it is scrolled down, so there is something above what shows.</summary>
    public bool HasAbove { get; init; }
    public string? Dialog { get; init; }

    public IEnumerable<Element> Controls => Items.Where(i => !i.IsText);
    public Element? Focused => Items.FirstOrDefault(i => i.Focused);

    /// <summary>Changes when anything a person would notice does.</summary>
    public string Signature
    {
        get
        {
            var hash = new HashCode();
            hash.Add(Window.Handle);
            hash.Add(Window.Title);
            foreach (var item in Items)
            {
                hash.Add(item.Role); hash.Add(item.Label); hash.Add(item.Value); hash.Add(item.On);
                hash.Add(item.Selected); hash.Add(item.Enabled); hash.Add(item.Bounds.Y / 8); hash.Add(item.Focused);
            }
            return hash.ToHashCode().ToString("x8");
        }
    }
}

public sealed record AppRef(string Name, string Id);

/// <summary>One thing Tasklark does.</summary>
public abstract record Step
{
    /// <summary>In words, for the person: "Click “Send”".</summary>
    public abstract string Title { get; }
    /// <summary>In words, for the planner's history: "click Send".</summary>
    public abstract string Done { get; }
    public virtual Element? Target => null;
    /// <summary>It reaches into an app, so the app has to be allowed.</summary>
    public virtual bool ActsInApp => true;

    public sealed record Click(Element Element) : Step
    {
        /// <summary>"Open the report" on a file opens it; "select" only selects it.</summary>
        public bool Opens { get; init; }
        /// <summary>With the mouse itself, for a control that says it was pressed and does nothing.</summary>
        public bool ByMouse { get; init; }
        /// <summary>The next step is known already, so nobody waits for more than the tick to show.</summary>
        public bool Flows { get; init; }
        public override string Title => $"Click \u201C{Element.ShownName}\u201D";
        public override string Done => "click " + Element.ShownName + (Element is { IsSwitch: true, On: { } on } ? on ? " (was on)" : " (was off)" : "");
        public override Element? Target => Element;
    }

    /// <summary>A place found by reading the picture of the window.</summary>
    public sealed record ClickPoint(int X, int Y, string Name) : Step
    {
        public override string Title => $"Click \u201C{Name}\u201D";
        public override string Done => "click " + Name;
    }

    public sealed record Type(string Text, Element? Into = null) : Step
    {
        /// <summary>What was in the field goes.</summary>
        public bool Replaces { get; init; }
        /// <summary>The next step is known already, so nobody waits for more than the text to show.</summary>
        public bool Flows { get; init; }
        /// <summary>Nothing new comes in.</summary>
        public bool Empties => Replaces && Text.Length == 0;
        public override string Title => Empties ? $"Clear \u201C{Into?.Label ?? "the field"}\u201D" : Into is null ? $"Type \u201C{Shown}\u201D" : $"Type \u201C{Shown}\u201D in {Into.Label}";
        public override string Done => Empties ? $"clear {Into?.Label ?? "the field"}" : $"type \"{Text}\"" + (Into is null ? "" : $" into {Into.Label}");
        public override Element? Target => Into;
        private string Shown => Text.Length > 60 ? Text[..60] + "\u2026" : Text;
    }

    /// <summary>A change to the text of a field: `Old` becomes `New`, or `New` goes to its end when there is no `Old`.</summary>
    public sealed record Edit(Element In, string Old, string New) : Step
    {
        /// <summary>For a look, such as bold: the keys, in place of new words.</summary>
        public KeyCombo? Keys { get; init; }
        /// <summary>Only the last or the first of several places; null for all.</summary>
        public bool? Last { get; init; }
        /// <summary>New words go before the text and not after it.</summary>
        public bool AtStart { get; init; }
        public override string Title => Keys is { } keys ? $"Mark \u201C{Short(Old)}\u201D and press {keys.Display}" : Old.Length == 0 ? $"Add \u201C{Short(New.Trim())}\u201D" : New.Length == 0 ? $"Take out \u201C{Short(Old)}\u201D" : $"Change \u201C{Short(Old)}\u201D to \u201C{Short(New)}\u201D";
        public override string Done => Keys is { } keys ? $"mark \"{Old}\" and press {keys.Display}" : Old.Length == 0 ? $"add \"{New.Trim()}\"" : New.Length == 0 ? $"take out \"{Old}\"" : $"change \"{Old}\" to \"{New}\"";
        public override Element? Target => In;
        private static string Short(string text) => text.Length > 60 ? text[..60] + "\u2026" : text;
    }

    public sealed record Press(KeyCombo Keys) : Step
    {
        /// <summary>"Open ten tabs" is one step.</summary>
        public int Times { get; init; } = 1;
        /// <summary>Another key follows at once, so nobody has to wait for the window to come to rest.</summary>
        public bool Flows { get; init; }
        private string Often => Times == 1 ? "" : $", {Times} times";
        public override string Title => $"Press {Keys.Display}{Often}";
        public override string Done => $"press {Keys.Display}{Often}";
    }

    /// <summary>`Amount` is in half windows.</summary>
    public sealed record Scroll(Direction Direction, int Amount, Element? At = null) : Step
    {
        /// <summary>To see whether the thing that was asked for is further on, not because scrolling was asked for.</summary>
        public bool Seeks { get; init; }
        public override string Title => Direction == Direction.Down ? "Scroll down" : "Scroll up";
        public override string Done => Direction == Direction.Down ? "scroll down" : "scroll up";
        public override Element? Target => At;
    }

    public sealed record OpenApp(AppRef App) : Step
    {
        public override string Title => $"Open {App.Name}";
        public override string Done => $"open {App.Name}";
        public override bool ActsInApp => false;
    }

    public sealed record OpenUrl(string Url, string? Browser) : Step
    {
        /// <summary>The tab it goes into, of the window `In`; null for a new one.</summary>
        public Element? At { get; init; }
        public WindowInfo? In { get; init; }
        /// <summary>A new one will do as well, should that tab not take it.</summary>
        public bool OrNew { get; init; }
        /// <summary>What comes next looks itself when the page has what it needs, and that is sooner than when it is at rest.</summary>
        public bool IsAwaited { get; init; }
        public override string Title => $"Open {(Uri.TryCreate(Url, UriKind.Absolute, out var u) ? u.Host : Url)}";
        public override string Done => At is null ? $"open {Url}" : $"open {Url} in the tab {At.Label}";
        public override bool ActsInApp => false;
    }

    /// <summary>A folder or a text file, made without a window. What is there already stays as it is.</summary>
    public sealed record MakeFile(string At, bool IsFolder, string Text) : Step
    {
        /// <summary>More is made right after it: only the last one is shown.</summary>
        public bool Quiet { get; init; }
        public override string Title => $"Make the {(IsFolder ? "folder" : "file")} \u201C{Path.GetFileName(At)}\u201D";
        public override string Done => $"make the {(IsFolder ? "folder" : "file")} {Path.GetFileName(At)}";
        public override bool ActsInApp => false;
    }

    public sealed record OpenFile(string At) : Step
    {
        /// <summary>A folder, in a new tab of the window in front.</summary>
        public bool InTab { get; init; }
        private string Where => InTab ? " in a new tab" : "";
        public override string Title => $"Open \u201C{Path.GetFileName(At)}\u201D{Where}";
        public override string Done => $"open {Path.GetFileName(At)}{Where}";
        public override bool ActsInApp => false;
    }

    /// <summary>To the recycle bin, from where it can come back.</summary>
    public sealed record DeleteFile(string At) : Step
    {
        public override string Title => $"Move \u201C{Path.GetFileName(At)}\u201D to the recycle bin";
        public override string Done => $"move {Path.GetFileName(At)} to the recycle bin";
        public override bool ActsInApp => false;
    }

    /// <summary>`To` is the whole new path. Nothing is ever put over what is there.</summary>
    public sealed record MoveFile(string At, string To, bool Copies) : Step
    {
        private bool IsRenamed => string.Equals(Path.GetDirectoryName(At), Path.GetDirectoryName(To), StringComparison.OrdinalIgnoreCase);
        public override string Title => IsRenamed ? $"Rename \u201C{Path.GetFileName(At)}\u201D to \u201C{Path.GetFileName(To)}\u201D" : $"{(Copies ? "Copy" : "Move")} \u201C{Path.GetFileName(At)}\u201D to {(Path.GetFileName(Path.GetDirectoryName(To)) is { Length: > 0 } folder ? folder : Path.GetDirectoryName(To))}";
        public override string Done => char.ToLowerInvariant(Title[0]) + Title[1..].Replace("\u201C", "").Replace("\u201D", "");
        public override bool ActsInApp => false;
    }

    /// <summary>A line more at the end of a text file.</summary>
    public sealed record WriteFile(string At, string Text) : Step
    {
        public override string Title => $"Write in \u201C{Path.GetFileName(At)}\u201D";
        public override string Done => $"write in {Path.GetFileName(At)}";
        public override bool ActsInApp => false;
    }

    /// <summary>The files of a folder window in another order, also by what has no head in view.</summary>
    public sealed record Arrange(string By, bool IsDown) : Step
    {
        public override string Title => $"Sort by {By}" + (By is "name" or "type" ? IsDown ? ", from the end" : "" : By == "size" ? IsDown ? ", biggest first" : ", smallest first" : IsDown ? ", newest first" : ", oldest first");
        public override string Done => Title.ToLowerInvariant();
    }

    public sealed record CloseWindow(string App) : Step
    {
        public override string Title => $"Close {App}";
        public override string Done => $"close {App}";
    }

    /// <summary>The tabs of one window, all at once.</summary>
    public sealed record CloseTabs(WindowInfo Of) : Step
    {
        /// <summary>Only those whose name says this.</summary>
        public string? About { get; init; }
        public string? Except { get; init; }
        /// <summary>The tab in front stays.</summary>
        public bool ButThis { get; init; }
        /// <summary>Just this one of them.</summary>
        public Element? Only { get; init; }
        public bool IsAll => About is null && Except is null && !ButThis;
        public override string Title => (ButThis ? "Close all other tabs" : About is null ? "Close all tabs" : $"Close the {About} tab{(Only is null ? "s" : "")}") + (Except is null ? "" : $" except {Except}");
        public override string Done => Title.ToLowerInvariant();
    }

    public sealed record CloseWindows(IReadOnlyList<WindowInfo> All) : Step
    {
        public override string Title => All.Count == 1 ? $"Close {All[0].AppName}" : $"Close {All.Count} windows";
        public override string Done => Title.ToLowerInvariant();
        public override bool ActsInApp => false;
    }

    public sealed record Place(WindowPlace Where) : Step
    {
        public override string Title => Where switch
        {
            WindowPlace.Maximize => "Maximize the window", WindowPlace.Minimize => "Minimize the window", WindowPlace.Restore => "Put the window back",
            WindowPlace.Center => "Center the window", WindowPlace.OtherScreen => "Move the window to the other screen", WindowPlace.HalfWidth => "Make the window half as wide",
            WindowPlace.Narrower or WindowPlace.Wider or WindowPlace.Shorter or WindowPlace.Taller or WindowPlace.Smaller or WindowPlace.Bigger => $"Make the window {Where.ToString().ToLowerInvariant()}",
            // "TopLeft" as "top left", "LeftHalf" as "left half".
            _ => "Move the window to the " + System.Text.RegularExpressions.Regex.Replace(Where.ToString(), "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant(),
        };
        public override string Done => Title.ToLowerInvariant();
    }

    /// <summary>Reading, when an agent asks for it.</summary>
    public sealed record Look : Step
    {
        public override string Title => "Read what the window shows";
        public override string Done => "read the window";
    }

    /// <summary>A command of the menu bar, without opening the menu.</summary>
    public sealed record Menu(IReadOnlyList<string> Path, uint Id) : Step
    {
        public override string Title => $"Choose {string.Join(" \u203A ", Path)}";
        public override string Done => "choose " + string.Join(" > ", Path);
    }

    /// <summary>To what plays, by way of Windows and not through a window.</summary>
    public sealed record Media(MediaAct Act, double Amount) : Step
    {
        public override string Title => Act switch
        {
            MediaAct.Pause => "Pause", MediaAct.Play => "Play", MediaAct.Next => "Play the next one", MediaAct.Previous => "Play the one before", MediaAct.To => $"Go to {MediaWords.Clock(Amount)}",
            MediaAct.By => $"Go {(Amount < 0 ? "back" : "on")} {MediaWords.Clock(Math.Abs(Amount))}", MediaAct.Mute => "Turn the sound off", MediaAct.Unmute => "Turn the sound on",
            MediaAct.Volume => $"Set the volume to {Amount:0} %", MediaAct.Louder => Amount < 0 ? "Turn it down" : "Turn it up",
            MediaAct.Faster => Amount < 0 ? "Play it slower" : "Play it faster", MediaAct.Speed => $"Play it at {Amount:0.##} times the speed", _ => "Full screen",
        };
        public override string Done => Title.ToLowerInvariant();
        public override bool ActsInApp => false;
    }

    /// <summary>To the PC itself.</summary>
    public sealed record Pc(PcAct Act, double Amount) : Step
    {
        public override string Title => Act switch
        {
            PcAct.Brightness => $"Set the brightness to {Amount:0} %", PcAct.Brighter => Amount < 0 ? "Dim the screen" : "Make the screen brighter",
            PcAct.Dark => "Turn on dark mode", _ => "Turn on light mode",
        };
        public override string Done => Title.ToLowerInvariant();
        public override bool ActsInApp => false;
    }

    /// <summary>Shut down, restart, sign out, sleep, screen off.</summary>
    public sealed record Power(PowerAct Act) : Step
    {
        /// <summary>Whatever is open ends: there is time to say "stop" first.</summary>
        public bool Waits => Act is PowerAct.ShutDown or PowerAct.Restart or PowerAct.SignOut;
        public string Doing => Act switch { PowerAct.ShutDown => "Shutting down", PowerAct.Restart => "Restarting", _ => "Signing out" };
        public override string Title => Act switch
        {
            PowerAct.ShutDown => "Shut down the PC", PowerAct.Restart => "Restart the PC", PowerAct.SignOut => "Sign out of Windows",
            PowerAct.Sleep => "Put the PC to sleep", _ => "Turn off the screen",
        };
        public override string Done => Title.ToLowerInvariant();
        public override bool ActsInApp => false;
    }

    /// <summary>A timer, an alarm or a reminder, for the time `Due`.</summary>
    public sealed record SetAlarm(DateTime Due, string Text, bool IsTimer) : Step
    {
        public override string Title => IsTimer ? $"Set a timer until {Due:t}" : Text.Length > 0 ? $"Remind you at {Due:t}" : $"Set an alarm for {Due:t}";
        public override string Done => Title.ToLowerInvariant();
        public override bool ActsInApp => false;
    }

    public sealed record CancelAlarms : Step
    {
        public override string Title => "Cancel the timers and alarms";
        public override string Done => "cancel the timers and alarms";
        public override bool ActsInApp => false;
    }

    /// <summary>Everything in the recycle bin, for good.</summary>
    public sealed record EmptyBin : Step
    {
        public override string Title => "Empty the recycle bin";
        public override string Done => "empty the recycle bin";
        public override bool ActsInApp => false;
    }

    /// <summary>Bluetooth or Wi-Fi on or off, by way of Windows and without the settings window.</summary>
    public sealed record Radio(string Kind, bool On) : Step
    {
        public override string Title => $"Turn {(On ? "on" : "off")} {Kind}";
        public override string Done => Title.ToLowerInvariant();
        public override bool ActsInApp => false;
    }

    /// <summary>Rows or files picked together, without opening any.</summary>
    public sealed record Choose(IReadOnlyList<Element> Elements) : Step
    {
        public override string Title => "Pick " + string.Join(", ", Elements.Take(3).Select(e => $"\u201C{e.ShownName}\u201D")) + (Elements.Count > 3 ? $" and {Elements.Count - 3} more" : "");
        public override string Done => "pick " + string.Join(", ", Elements.Take(8).Select(e => e.ShownName));
    }

    /// <summary>Lines drawn inside one control, each point from 0 to 1 across it.</summary>
    public sealed record Drag(IReadOnlyList<IReadOnlyList<(double X, double Y)>> Lines, Element On) : Step
    {
        /// <summary>The area was seen on a picture, and Windows knows no control there.</summary>
        public bool OnPicture { get; init; }
        public override string Title => $"Draw in \u201C{On.Label}\u201D";
        public override string Done => "draw in " + On.Label;
        public override Element? Target => OnPicture ? null : On;
    }

    /// <summary>Show where something is, without touching it.</summary>
    public sealed record Point(Element Element) : Step
    {
        public IReadOnlyList<Element> Others { get; init; } = [];
        public override string Title => Others.Count == 0 ? $"Here is \u201C{Element.Label}\u201D" : $"Here are {string.Join(", ", Others.Prepend(Element).Select(e => $"\u201C{e.Label}\u201D"))}";
        public override string Done => "point at " + Element.Label;
        public override Element? Target => Element;
        public override bool ActsInApp => false;
    }
}
