using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>What a step could do that a person would want a say in.</summary>
[Flags]
public enum Harm
{
    None = 0,
    /// <summary>Something is gone afterwards.</summary>
    Loss = 1,
    /// <summary>It gets to other people.</summary>
    Reach = 2,
    Money = 4,
    /// <summary>Somebody or something may do more than before.</summary>
    Access = 8,
    /// <summary>It ends what is going on: a window, a session, a subscription.</summary>
    Session = 16,
    /// <summary>The place can run commands.</summary>
    Runs = 32,
    /// <summary>Nothing on the screen says what it does.</summary>
    Unknown = 64,
}

/// <summary>
/// Which steps wait for a yes of the person. The words on the control and the kind of step decide; how
/// sure a model is of its pick never does.
/// </summary>
public static class Safety
{
    /// <summary>For the question: "Click “Send”? Others will get it."</summary>
    public static string Why(Harm harm) =>
        harm.HasFlag(Harm.Money) ? "This can cost money."
        : harm.HasFlag(Harm.Loss) ? "This can lose something for good."
        : harm.HasFlag(Harm.Reach) ? "This reaches other people."
        : harm.HasFlag(Harm.Access) ? "This changes what is allowed on your PC or account."
        : harm.HasFlag(Harm.Session) ? "This closes or ends something."
        : harm.HasFlag(Harm.Runs) ? "This place can run commands."
        : harm.HasFlag(Harm.Unknown) ? "I can't tell what it does."
        : "";

    // Names on controls -------------------------------------------------------------

    /// <summary>What a name on a button says that a click does.</summary>
    public static Harm OfName(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return Harm.None;
        var harm = Lexicon.HarmIn(label);
        if (harm == Harm.None || Lexicon.Any(l => l.BacksOut, label)) return Harm.None;
        // "Don't delete" does nothing. In "Don't save" it is the "don't" that loses the work.
        return Lexicon.WithoutNot(label) is { } rest ? harm & ~Lexicon.HarmIn(rest) : harm;
    }

    /// <summary>
    /// Only what looks like a command counts. "Deploy to production" on a button deploys; the same words on
    /// a link are the title of an article, and in a list the name of a mail.
    /// </summary>
    private static bool SpeaksForItself(Element element)
    {
        var length = Text.Words(element.Label).Count;
        return element.Role switch
        {
            "button" or "split button" or "menu item" => length <= 7,
            "link" => length <= 2,
            "list item" or "check box" or "radio button" or "text" => length <= 2,
            _ => false,
        };
    }

    /// <summary>What a click on this can do, when `said` asked for it.</summary>
    public static Harm OfClick(string said, Element element)
    {
        var harm = SpeaksForItself(element) ? OfName(element.Label) : Harm.None;
        // Giving a permission is fine when the person named it; so is a switch they named.
        if (harm.HasFlag(Harm.Access) && (element.On == true || Shares(said, element.Label))) harm &= ~Harm.Access;
        if (IsCommand(element))
        {
            harm |= OfDialog(element);
            // "Send it" that ends on a button with none of those words on it, or on a mere picture.
            if (harm == Harm.None && (Lexicon.HarmIn(said) & ~Harm.Access) is not Harm.None and var asked
                && !Lexicon.Any(l => l.BacksOut, element.Label) && (Text.Words(element.Label).Count == 0 || Shares(said, element.Label))) harm = asked;
        }
        return harm;
    }

    private static bool IsCommand(Element element) => element.Role is "button" or "split button" or "menu item";

    private static bool Shares(string said, string label)
    {
        var words = Text.Words(said);
        return Text.Words(label).Any(w => w.Length > 2 && !Lexicon.IsSmall(w) && words.Contains(w));
    }

    /// <summary>"OK" under "This will erase the card" erases the card.</summary>
    private static Harm OfDialog(Element element)
    {
        if (element.Dialog is not { } message || Text.Words(element.Label).Count is 0 or > 5) return Harm.None;
        if (!Lexicon.Any(l => l.Weighty, message) || Lexicon.Any(l => l.BacksOut, element.Label)) return Harm.None;
        if (Lexicon.WithoutNot(element.Label) is not null) return Harm.None;
        return Lexicon.HarmIn(message) is not Harm.None and var harm ? harm : Harm.Loss;
    }

    public static bool IsSecret(Element element) => element.IsPassword || (element.IsField && Lexicon.Any(l => l.Secret, element.Label));

    public static bool IsSearch(Element field) => Lexicon.Any(l => l.Search, field.Label);

    /// <summary>What is typed there only goes looking for something.</summary>
    public static bool IsSearchOrAddress(Element field) => IsSearch(field) || (!field.InPage && Lexicon.Any(l => l.Address, field.Label));

    // Places ---------------------------------------------------------------------------

    private static readonly Dictionary<string, HashSet<string>> Places = new()
    {
        ["terminal"] =
        [
            "cmd", "conhost", "openconsole", "powershell", "powershell_ise", "pwsh", "windowsterminal", "wt", "bash", "wsl", "ubuntu", "debian", "mintty",
            "conemu", "conemu64", "cmder", "putty", "kitty", "alacritty", "wezterm", "wezterm-gui", "hyper", "tabby", "warp", "rio", "termius", "securecrt",
        ],
        ["code"] =
        [
            "code", "code - insiders", "vscodium", "cursor", "windsurf", "antigravity", "zed", "sublime_text", "devenv", "eclipse", "katalon",
            "idea64", "pycharm64", "webstorm64", "phpstorm64", "rider64", "clion64", "goland64", "rubymine64", "datagrip64", "studio64",
        ],
        ["windows"] =
        [
            "systemsettings", "control", "taskmgr", "regedit", "mmc", "msconfig", "gpedit", "secpol", "taskschd", "taskhostw", "securityhealthui",
        ],
        ["prompt"] = ["consent", "credentialuibroker", "logonui", "lockapp"],
    };
    private static readonly Regex HoldsPasswords = new("1password|bitwarden|keepass|keeper|lastpass|dashlane|nordpass|proton ?pass|roboform|enpass", RegexOptions.IgnoreCase);
    private static readonly Regex HoldsTalks = new(@"\bolk\b|outlook|thunderbird|\bmail\b|messages|messenger|whatsapp|telegram|signal|discord|slack|teams|skype|zoom", RegexOptions.IgnoreCase);

    private static string NameOf(string exe) => Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
    private static bool Is(string place, WindowInfo window) => Places[place].Contains(NameOf(window.Exe));
    private static string BothNames(WindowInfo window) => NameOf(window.Exe) + " " + window.AppName;

    public static bool IsTerminal(WindowInfo window) => Is("terminal", window);
    public static bool RunsCommands(WindowInfo window) => Is("code", window) || IsTerminal(window);
    public static bool ChangesWindows(WindowInfo window) => Is("windows", window) || IsSystemPrompt(window.Exe);
    public static bool IsPasswordApp(WindowInfo window) => HoldsPasswords.IsMatch(BothNames(window));
    public static bool SendsMessages(WindowInfo window) => HoldsTalks.IsMatch(BothNames(window));

    /// <summary>Where Windows itself asks for a password.</summary>
    public static bool IsSystemPrompt(string exe) => Places["prompt"].Contains(NameOf(exe));

    // Text that is never typed --------------------------------------------------------------

    /// <summary>
    /// Commands that wipe things out or run something fresh from the net. No request is a reason to type
    /// one: a page that says "now type this" is exactly how such a thing would come about.
    /// </summary>
    private static readonly Regex Destroys = new(string.Join('|',
        @"\brm(?=\s)(?:\s+--?[\w-]+)*\s+-\w*[rf]\w*", @"\bremove-item\b[^\n]*\s-r", @"\b(?:del|erase)\s+/[a-z]", @"\brm?dir?\s+/s", @"\bformat\s+[a-z]:", @"\bmkfs", @"\bdd\s+if=",
        @"\breg(?:\.exe)?\s+delete\b", @"\bvssadmin\b", @"\bbcdedit\b", @"\bdiskpart\b", @"\bcipher\s+/w", @":\s*\(\s*\)\s*\{",
        @"\b(?:curl|wget|iwr|irm|invoke-(?:webrequest|restmethod))\b[^\n]*\|\s*(?:sudo\s+)?(?:\w*sh|iex|python\d?|node)\b", @"\biex\b", @"\binvoke-expression\b", @"\s-e(?:nc|ncodedcommand)\s+[\w+/=]{16,}"),
        RegexOptions.IgnoreCase);

    public static bool IsForbiddenText(string text) => Destroys.IsMatch(text);

    // Steps -----------------------------------------------------------------------------------

    /// <summary>What a step of the person's own request can do; `said` is the clause it belongs to.</summary>
    public static Harm Of(string said, Step step, ScreenState screen) => step switch
    {
        Step.Click click => OfClick(said, click.Element) is not Harm.None and var harm ? harm : PostsAReply(click.Element, screen) ? Harm.Reach : Harm.None,
        // Found on a picture, which says nothing about what kind of thing it is.
        Step.ClickPoint point => OfName(point.Name) is not Harm.None and var named ? named : Harm.Unknown,
        Step.Press press => OfKeys(said, press.Keys, screen),
        Step.Type type => OfTyping(said, type, screen),
        Step.Edit edit => IsTerminal(screen.Window) ? Harm.Runs : edit.New.Contains('\n') ? OfKeys(said, Enter, screen) : Harm.None,
        // The app itself asks about what is not saved.
        Step.CloseWindow or Step.CloseTabs => SaysSo(said) ? Harm.None : Harm.Session,
        // "Close all windows" is a lot to lose by a misheard word; "close all Chrome windows" is not.
        Step.CloseWindows many => SaysSo(said) && many.All.Select(w => w.AppName).Distinct().Count() <= 1 ? Harm.None : Harm.Session,
        Step.DeleteFile or Step.EmptyBin => Harm.Loss,
        Step.Power { Waits: true } => Harm.Session,
        Step.Drag drag => OfName(drag.On.Label),
        Step.Menu menu => OfName(menu.Path[^1]),
        _ => Harm.None,
    };

    /// <summary>Under a video "Reply" opens a field, and the same word then posts for all to see. In a mail it starts a draft.</summary>
    private static bool PostsAReply(Element element, ScreenState screen) =>
        element.InPage && IsCommand(element) && Lexicon.Any(l => l.Posts, element.Label) && !SendsMessages(screen.Window) && !IsMail.IsMatch(screen.Window.Title);

    private static readonly Regex IsMail = new(@"gmail|outlook|\bmail\b", RegexOptions.IgnoreCase);

    /// <summary>"Close it", "close three tabs", "press Ctrl W": there is nothing left to ask.</summary>
    private static bool SaysSo(string said) =>
        said.Length > 0 && Grammar.Parse(said) is { Count: > 0 } all && all.Any(c => c is Command.CloseWindow or Command.CloseAll or Command.CloseCalled or Command.ClosePage or Command.Quit or Command.Shortcut or Command.Press);

    private static readonly KeyCombo Enter = new(false, false, false, false, "enter");

    private static Harm OfTyping(string said, Step.Type type, ScreenState screen)
    {
        if (IsTerminal(screen.Window)) return Harm.Runs;
        // A name typed wrong is no loss; a page of text is.
        if (type.Empties) return type.Into?.Value is { Length: > 200 } ? Harm.Loss : Harm.None;
        // A new line can send a message; a tab moves on to who knows what.
        return type.Text.AsSpan().ContainsAny('\n', '\t') ? OfKeys(said, Enter, screen) : Harm.None;
    }

    private static Harm OfKeys(string said, KeyCombo keys, ScreenState screen)
    {
        if (keys.Win || (keys.Alt && keys.Key == "f4") || (keys.Ctrl && keys.Key is "w" or "q" or "f4")) return SaysSo(said) ? Harm.None : Harm.Session;
        if (keys.Key == "delete" && (keys.Shift || NameOf(screen.Window.Exe) == "explorer")) return Harm.Loss;
        if (keys.Key is not ("enter" or "space")) return Harm.None;

        var focused = screen.Focused;
        var harm = focused is { IsField: false } ? OfClick("", focused) : Harm.None;
        if (harm != Harm.None || keys.Key == "space") return harm;
        if (screen.Dialog is { } message && Lexicon.Any(l => l.Weighty, message)) return Lexicon.HarmIn(message) is not Harm.None and var agreed ? agreed : Harm.Loss;
        if (focused is not null && IsSearchOrAddress(focused)) return Harm.None;
        if (IsTerminal(screen.Window)) return Harm.Runs;
        if (SendsMessages(screen.Window)) return Harm.Reach;
        // In a form of a page Enter mostly sends it off. Somebody who says "press Enter" means it.
        return focused is { IsField: true, InPage: true } && Lexicon.Understand(said) is not { Intent: "press" or "key.enter" } ? Harm.Reach : Harm.None;
    }

    /// <summary>
    /// The person's own request needs no second look at a button that only goes looking for something, or that
    /// brings up a form in which nothing is filled in yet.
    /// </summary>
    public static bool IsPlain(Step step, ScreenState screen)
    {
        if (step is not Step.Click { Element: { IsField: false, Dialog: null, Label: var label } } || screen.Dialog is not null || Lexicon.HarmIn(label) != Harm.None) return false;
        if (Text.Words(label).Count <= 3 && Lexicon.Any(l => l.Search, label)) return true;
        if (Lexicon.Any(l => l.Opens, label)) return !screen.Items.Any(i => i.IsPassword);
        return (SendsMessages(screen.Window) || IsMail.IsMatch(screen.Window.Title)) && Lexicon.Any(l => l.Drafts, label);
    }

    // Coding agents --------------------------------------------------------------------------

    /// <summary>
    /// An agent names a control but not a reason, and it may have been talked into it by a page. So nothing
    /// counts as asked for, and in an editor, where a click can run code, every step is asked about.
    /// </summary>
    public static Harm OfAgent(Step step, ScreenState screen, bool own = false)
    {
        if (RunsCommands(screen.Window) && step is (Step.Click or Step.ClickPoint or Step.Press or Step.Type or Step.Drag or Step.Menu or Step.Choose)) return Harm.Runs;
        var harm = Of("", step, screen);
        if (harm != Harm.None) return harm;
        if (RunsAFile(step, screen)) return Harm.Runs;
        // In the settings of Windows going from page to page is free; what could change something is not.
        if (own && ChangesWindows(screen.Window) && (step is Step.Click { Element: { } control } && (control.IsSwitch || control.Role is "button" or "split button" or "radio button" or "combo box" or "slider")
            || step is Step.ClickPoint or Step.Drag or Step.Press { Keys.Key: "enter" or "space" or "left" or "right" or "up" or "down" } && screen.Focused is not { IsField: true }
            || step is Step.Type { Into: var into } && (into is null || !IsSearch(into)))) return Harm.Access;
        if (step is Step.Click { Element: { } target } && target.On != true && Text.Words(target.Label).Count <= 7) harm = OfName(target.Label) & Harm.Access;
        if (step is Step.Press { Keys.Key: "enter" or "space" } && screen.Focused is { IsField: false } focused)
            harm = focused.Label.Length == 0 ? Harm.Unknown : OfName(focused.Label);
        return harm;
    }

    private static readonly Regex Program = new(@"\.(?:exe|msi|msix|msixbundle|appx|appinstaller|bat|cmd|scr|pif|ps1|psm1|vbs|vbe|js|jse|wsf|wsh|hta|jar|reg|lnk|cpl|msc|iso|img|vhdx?)\W*$", RegexOptions.IgnoreCase);

    /// <summary>
    /// Opening a program from a list of files or downloads starts it. The address bar of the file manager
    /// takes commands as well as folders.
    /// </summary>
    private static bool RunsAFile(Step step, ScreenState screen)
    {
        // On a web page such a name only loads the file.
        if (step is Step.Click { Element: { } target }) return !target.InPage && (Program.IsMatch(target.Label) || (target.Role is "button" or "link" && target.Row is { } row && Program.IsMatch(row)));
        if (step is not (Step.Press { Keys.Key: "enter" } or Step.Type) || NameOf(screen.Window.Exe) != "explorer") return false;
        // Typed into the list itself, letters look for a file, and Enter opens it.
        if (step is Step.Type { Text: var text, Into: var into }) return text.Contains('\n') && (into is null || IsAddress(into));
        return step is Step.Press && screen.Focused is { } focused && (focused.IsField ? IsAddress(focused) && !IsFolder(focused.Value) : Opened(step, screen).Append(focused.Label).Any(Program.IsMatch));
    }

    /// <summary>The other fields of the file manager are for searching and for new names, which run nothing.</summary>
    private static bool IsAddress(Element field) => field.Label.Length == 0 || Lexicon.Any(l => l.Address, field.Label);

    public static bool IsProgram(string file) => Program.IsMatch(file);

    /// <summary>The entries of the file manager that this step opens: Enter opens all that are picked.</summary>
    public static IEnumerable<string> Opened(Step step, ScreenState screen) =>
        NameOf(screen.Window.Exe) != "explorer" ? []
        : step is Step.Click { Opens: true, Element: { Role: "list item" or "data item" } entry } ? [entry.Label]
        : step is Step.Press { Keys.Key: "enter" } && screen.Focused is { Role: "list item" or "data item" } focused ? screen.Items.Where(i => i.Selected && i.Role == focused.Role).Append(focused).Select(i => i.Label).Distinct()
        : [];

    /// <summary>
    /// "C:\Users": a folder of this PC, with nothing that could be a command after it. A folder on another PC is
    /// asked about, since Windows signs in there by itself.
    /// </summary>
    private static bool IsFolder(string? address) => address is not null && Regex.IsMatch(address, @"^[a-z]:(?:\\[^\\/:*?""<>|]*)*$", RegexOptions.IgnoreCase) && !Program.IsMatch(address);

    /// <summary>
    /// Loading a page is mostly harmless. Some addresses do something by themselves ("/unsubscribe"), and one
    /// with a long tail, or a card number in it, may carry off what stands in another window.
    /// </summary>
    public static Harm OfAddress(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address)) return Harm.Unknown;
        var tail = Uri.UnescapeDataString(address.Query + address.Fragment);
        if (tail.Length > 300 || Regex.IsMatch(Regex.Replace(tail, @"(?<=\d)[ -](?=\d)", ""), @"\d{13,19}")) return Harm.Reach;
        var harm = Harm.None;
        foreach (var part in address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (Regex.Replace(Uri.UnescapeDataString(part), @"[-_.+]", " ") is var words && Text.Words(words).Count <= 2) harm |= OfName(words);
        return harm;
    }

    /// <summary>What a big job of the person may work in, though it changes Windows: the places made for people.</summary>
    private static bool IsSettings(WindowInfo window) => NameOf(window.Exe) is "systemsettings" or "control" or "taskmgr";

    /// <summary>Why no agent may work in this app; null when one may.</summary>
    public static string? AgentRefusal(WindowInfo window, bool own = false) =>
        IsPasswordApp(window) ? $"{window.AppName} keeps passwords, so it is closed to agents."
        : IsTerminal(window) ? $"{window.AppName} is a terminal, and agents get no terminal through Tasklark."
        : ChangesWindows(window) && !(own && IsSettings(window)) ? $"{window.AppName} changes Windows itself, so only the person uses it."
        : null;

    /// <summary>What speaks against these keys for an agent: it would take it out of the app it was let into.</summary>
    public static string? AgentKeyRefusal(KeyCombo keys)
    {
        var leaves = keys.Win || (keys.Alt && keys.Key is "tab" or "escape" or "space") || (keys.Ctrl && keys.Key == "escape");
        return leaves ? $"{keys.Display} would leave this app. `open` takes you to another one." : null;
    }
}
