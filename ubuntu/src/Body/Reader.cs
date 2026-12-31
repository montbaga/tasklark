using System.Collections.Concurrent;
using System.Diagnostics;
using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>
/// Reads what a window shows in the way a screen reader does, by asking its app. Each part of a window is asked for
/// separately, so all the questions of one level go out together and nobody waits for them one by one.
/// </summary>
public sealed class Reader
{
    private const int Most = 6000, MostItems = 1500, MostInOne = 400;
    private const string Part = "org.a11y.atspi.Accessible", Place = "org.a11y.atspi.Component", Registry = "org.a11y.atspi.Registry", Root = "/org/a11y/atspi/accessible/root";
    private const uint InWindow = 1;

    // Asking ------------------------------------------------------------------------------

    private static Task<T> Ask<T>(Node at, string face, string method, MessageValueReader<T> read, string? signature = null, Bus.Fill? fill = null, int ms = 1500) => Bus.Apps.AskAsync(at.App, at.Path, face, method, read, signature, fill, ms);

    private static Task<List<Node>> KidsOf(Node at) => Ask(at, Part, "GetChildren", (m, _) =>
    {
        var r = m.GetBodyReader();
        var all = new List<Node>();
        for (var end = r.ReadArrayStart(DBusType.Struct); r.HasNext(end);)
        {
            r.AlignStruct();
            all.Add(new Node(r.ReadString(), r.ReadObjectPathAsString()));
        }
        return all;
    });

    private static Task<ulong> StatesOf(Node at) => Ask(at, Part, "GetState", (m, _) => m.GetBodyReader().ReadArrayOfUInt32() is { Length: > 0 } s ? s[0] | (s.Length > 1 ? (ulong)s[1] << 32 : 0) : 0ul);
    private static Task<uint> KindOf(Node at) => Ask(at, Part, "GetRole", (m, _) => m.GetBodyReader().ReadUInt32());
    private static Task<string[]> FacesOf(Node at) => Ask(at, Part, "GetInterfaces", (m, _) => m.GetBodyReader().ReadArrayOfString());
    private static async Task<string> NameOf(Node at) => await Bus.Apps.GetAsync(at.App, at.Path, Part, "Name", 1500).ConfigureAwait(false) is { Type: VariantValueType.String } name ? name.GetString() : "";
    private static Task<Box> BoxOf(Node at) => Ask(at, Place, "GetExtents", (m, _) =>
    {
        var r = m.GetBodyReader();
        r.AlignStruct();
        return new Box(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
    }, "u", (ref MessageWriter w) => w.WriteUInt32(InWindow));

    private static async Task First(Seen one)
    {
        try
        {
            var (states, kind) = (StatesOf(one.At), KindOf(one.At));
            (one.States, one.Kind) = (await states.ConfigureAwait(false), (Kind)await kind.ConfigureAwait(false));
        }
        catch (BusException) { one.IsLost = true; }
    }

    private static async Task Rest(Seen one)
    {
        try
        {
            var all = Bus.Apps.AskAsync(one.At.App, one.At.Path, "org.freedesktop.DBus.Properties", "GetAll", (m, _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), "s", (ref MessageWriter w) => w.WriteString(Part), 1500);
            var (box, faces) = (BoxOf(one.At), FacesOf(one.At));
            // A text has nothing in it that a person would see apart from it.
            var kids = one.Kind == Kind.Static ? null : KidsOf(one.At);
            var said = await all.ConfigureAwait(false);
            one.Name = said.TryGetValue("Name", out var name) && name.Type == VariantValueType.String ? name.GetString().Trim() : "";
            one.Description = said.TryGetValue("Description", out var more) && more.Type == VariantValueType.String ? more.GetString().Trim() : "";
            one.Faces = await faces.ConfigureAwait(false);
            if (kids is not null) one.Kids.AddRange((await kids.ConfigureAwait(false)).Where(k => !k.IsNone).Take(MostInOne).Select(k => new Seen(k, one)));
            try { one.Box = await box.ConfigureAwait(false); }
            catch (BusException) { }
        }
        catch (BusException) { one.IsLost = true; }
    }

    private static async Task<string> WordsOf(Node at, int most)
    {
        try { return await Ask(at, "org.a11y.atspi.Text", "GetText", (m, _) => m.GetBodyReader().ReadString(), "ii", (ref MessageWriter w) => { w.WriteInt32(0); w.WriteInt32(most); }).ConfigureAwait(false); }
        catch (BusException) { return ""; }
    }

    /// <summary>All that shows below `root`, level by level. What is hidden is left out with all that is in it.</summary>
    private static async Task<(Seen Root, bool IsAll)> Walk(Node root)
    {
        var top = new Seen(root, null);
        var level = new List<Seen> { top };
        var (count, isAll) = (0, true);
        while (level.Count > 0)
        {
            await Task.WhenAll(level.Select(First)).ConfigureAwait(false);
            // Something scrolled out of view tells that there is more.
            var shown = level.Where(s => !s.IsLost && (s == top || s.Is(State.Showing))).ToList();
            foreach (var gone in level.Except(shown)) gone.Parent!.Kids.Remove(gone);
            isAll &= shown.Count == level.Count || !level.Except(shown).Any(s => s.Above().Any(a => a.IsPage || a.Kind is Kind.ScrollPane));
            if ((count += shown.Count) > Most) return (top, false);
            await Task.WhenAll(shown.Select(Rest)).ConfigureAwait(false);
            level = [.. shown.SelectMany(s => s.Kids)];
        }
        return (top, isAll);
    }

    // From a window to its app -----------------------------------------------------------------

    private readonly ConcurrentDictionary<string, int> _processes = new();

    private async Task<int> ProcessOf(string app)
    {
        if (_processes.TryGetValue(app, out var known)) return known;
        try
        {
            var process = await Bus.Apps.AskAsync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "GetConnectionUnixProcessID", (m, _) => (int)m.GetBodyReader().ReadUInt32(), "s", (ref MessageWriter w) => w.WriteString(app), 1500).ConfigureAwait(false);
            return _processes[app] = process;
        }
        catch (BusException) { return 0; }
    }

    private sealed record Top(Node At, string Name, ulong States, Kind Kind, Box Box);

    /// <summary>All windows of the app behind a window, menus and small ones too.</summary>
    private async Task<List<Top>> TopsOf(ShellWindow window)
    {
        try
        {
            var apps = await KidsOf(new Node(Registry, Root)).ConfigureAwait(false);
            var ids = await Task.WhenAll(apps.Select(a => ProcessOf(a.App))).ConfigureAwait(false);
            var own = apps.Zip(ids).Where(p => p.Second == window.Pid).Select(p => p.First).ToList();
            // In a snap or a flatpak somebody else speaks for the app: then its name has to do.
            if (own.Count == 0)
            {
                var names = await Task.WhenAll(apps.Select(async a => { try { return await NameOf(a).ConfigureAwait(false); } catch (BusException) { return ""; } })).ConfigureAwait(false);
                own = [.. apps.Zip(names).Where(p => p.Second.Length > 2 && (Same(window.Cls, p.Second) || Same(window.App.Replace(".desktop", ""), p.Second))).Select(p => p.First)];
            }
            var kids = (await Task.WhenAll(own.Select(async a => { try { return await KidsOf(a).ConfigureAwait(false); } catch (BusException) { return []; } })).ConfigureAwait(false)).SelectMany(k => k).Where(k => !k.IsNone).Take(60);
            return [.. (await Task.WhenAll(kids.Select(Of)).ConfigureAwait(false)).OfType<Top>()];
        }
        catch (BusException e) { Log.Write("read", e.Message); return []; }

        static bool Same(string a, string b) => Text.Normalized(a) == Text.Normalized(b) || Text.Normalized(a).EndsWith(' ' + Text.Normalized(b), StringComparison.Ordinal);
        static async Task<Top?> Of(Node at)
        {
            try
            {
                var (name, states, kind, box) = (NameOf(at), StatesOf(at), KindOf(at), BoxOf(at));
                await Task.WhenAll(name, states, kind).ConfigureAwait(false);
                Box size = default;
                try { size = await box.ConfigureAwait(false); } catch (BusException) { }
                return new Top(at, name.Result, states.Result, (Kind)kind.Result, size);
            }
            catch (BusException) { return null; }
        }
    }

    /// <summary>The one of an app's windows that this is: by its title, its size, and whether it is in front.</summary>
    private static Top? Match(IEnumerable<Top> tops, ShellWindow window) =>
        tops.Select(t => (Top: t, Points: (t.Name == window.Title ? 4 : 0) + (IsSize(t.Box, window.Box) || IsSize(t.Box, window.Full) ? 2 : 0) + ((t.States >> (int)State.Active & 1) != 0 == window.Front ? 1 : 0) + ((t.States >> (int)State.Showing & 1) != 0 ? 1 : 0)))
            .Where(p => p.Points >= 2).OrderByDescending(p => p.Points).Select(p => p.Top).FirstOrDefault();

    private static bool IsSize(Box one, Box other) => Math.Abs(one.Width - other.Width) <= 1 && Math.Abs(one.Height - other.Height) <= 1 && one.Width > 0;

    /// <summary>Where the app counts from: some begin at the frame a person sees, some at the shadow around it.</summary>
    private static (int X, int Y) Origin(Box top, ShellWindow window) =>
        IsSize(top, window.Full) && !IsSize(top, window.Box) ? (window.Full.X - top.X, window.Full.Y - top.Y) : (window.Box.X - top.X, window.Box.Y - top.Y);

    // Reading -----------------------------------------------------------------------------------

    public ScreenState Read(WindowInfo window, ShellView view) => ReadAsync(window, view).GetAwaiter().GetResult();

    private async Task<ScreenState> ReadAsync(WindowInfo window, ShellView view)
    {
        if (view.Of(window.Handle) is not { } front) return new ScreenState(window, []);
        var items = new List<Element>();
        var dialogs = new List<string>();
        var (partial, above) = (false, false);
        var tops = await TopsOf(front).ConfigureAwait(false);
        var main = Match(tops, front);
        // A dialog may be a window of its own over this one, and come from another program: the one that opens files does.
        foreach (var over in view.Windows.Where(w => w.Parent == front.Id && !w.Min))
        {
            var theirs = over.Pid == front.Pid ? tops : await TopsOf(over).ConfigureAwait(false);
            if (Match(theirs.Where(t => t != main), over) is not { } dialog) continue;
            var start = items.Count;
            await Into(dialog, over, true).ConfigureAwait(false);
            if (over.Kind == "dialog") MarkDialog(start, over.Title);
        }
        // An open menu, in the apps that make a window of it.
        foreach (var menu in view.Windows.Where(w => w.Pid == front.Pid && w.Kind == "other" && w.Parent != front.Id))
            if (Match(tops.Where(t => t != main && t.Kind != Kind.ToolTip && (t.States >> (int)State.Showing & 1) != 0), menu) is { } open) await Into(open, menu, true).ConfigureAwait(false);
        if (main is not null) await Into(main, front, false).ConfigureAwait(false);
        return new ScreenState(window, items) { Partial = partial, HasAbove = above, Dialog = dialogs.Count > 0 ? string.Join(' ', dialogs) : null };

        async Task Into(Top top, ShellWindow at, bool isPopup)
        {
            var (root, isAll) = await Walk(top.At).ConfigureAwait(false);
            var all = root.Below().ToList();
            await Task.WhenAll(all.Where(WantsWords).Select(async s => s.Words = await WordsOf(s.At, 2000).ConfigureAwait(false))).ConfigureAwait(false);
            partial |= !isAll;
            above |= all.Any(s => s.IsPage && s.Kids.Any(k => k.Box.Y < s.Box.Y - 4 && !k.Box.IsEmpty));
            var origin = Origin(root.Box.IsEmpty ? top.Box : root.Box, at);
            var isBrowser = Urls.BrowserOf(window.Exe) is not null;
            var start = items.Count;
            foreach (var item in Elements(root, origin, at.Box, isBrowser)) if (items.Count < MostItems) items.Add(item); else partial = true;
            // A dialog that is drawn inside its window.
            foreach (var dialog in all.Where(s => s.Kind is Kind.Dialog or Kind.Alert && s.Is(State.Modal) && !s.Box.IsEmpty).Take(1))
            {
                var inside = dialog.Below().Select(b => b.At.Id).ToHashSet();
                var message = Text.OneLine(dialog.Name + " " + string.Join(' ', items.Skip(start).Where(i => i.IsText && inside.Contains(i.RuntimeId)).Select(i => i.Label)), 600);
                for (var i = start; i < items.Count; i++) if (inside.Contains(items[i].RuntimeId)) items[i] = items[i] with { Dialog = message };
                dialogs.Add(message);
            }
        }

        void MarkDialog(int from, string title)
        {
            var message = Text.OneLine(title + " " + string.Join(' ', items.Skip(from).Where(i => i.IsText).Select(i => i.Label)), 600);
            for (var i = from; i < items.Count; i++) items[i] = items[i] with { Dialog = message };
            dialogs.Add(message);
        }
    }

    private static bool WantsWords(Seen one) => one.Has("Text") && one.Kind != Kind.PasswordText
        && (IsField(one.Kind) || one.Kind is Kind.ComboBox or Kind.Terminal or Kind.DocumentText or Kind.DocumentFrame or Kind.SpinButton || one.Name.Length == 0 && one.Kids.Count == 0 && IsWords(one.Kind));
    private static bool IsField(Kind kind) => kind is Kind.Text or Kind.Entry or Kind.PasswordText or Kind.SpinButton or Kind.EditBar or Kind.Autocomplete;
    private static bool IsWords(Kind kind) => kind is Kind.Label or Kind.Static or Kind.Heading or Kind.Paragraph or Kind.Caption or Kind.Notification or Kind.Section or Kind.StatusBar;

    internal static List<Element> Elements(Seen root, (int X, int Y) origin, Box window, bool isBrowser)
    {
        var items = new List<Element>();
        List<(int At, Element Row, bool IsPressed)> nameless = [];
        List<Element> texts = [];
        foreach (var one in root.Below())
        {
            if (one.Box.IsEmpty) continue;
            var box = one.Box with { X = one.Box.X + origin.X, Y = one.Box.Y + origin.Y };
            if (box.Intersect(window).IsEmpty) continue;
            var page = one.Above().LastOrDefault(a => a.IsPage);
            // What is on a page, but above or below what shows of it.
            if (page is not null && one.Box.Intersect(page.Box).IsEmpty) continue;
            if (ToElement(one, box, page is not null) is { } item)
            {
                // A button that is called "Save" and has the text "Save" in it is one thing.
                if (item.IsText && one.Above().Take(4).Any(a => a.Name == item.Label && RoleOf(a) is not (null or "text" or "document"))) continue;
                items.Add(item);
                if (item.IsText) texts.Add(item);
            }
            else if (!isBrowser && ToElement(one, box, page is not null, "?") is { IsText: false } row) nameless.Add((items.Count, row, one.Has("Action")));
        }
        foreach (var (at, row) in Rows.Named(nameless, texts, items).ToList().AsEnumerable().Reverse()) items.Insert(at, row);
        return items;
    }

    private static string? RoleOf(Seen one) => one.Kind switch
    {
        Kind.PushButton or Kind.PushButtonMenu or Kind.ToggleButton or Kind.Switch => "button",
        Kind.CheckBox => "check box", Kind.RadioButton => "radio button", Kind.ComboBox => "combo box", Kind.Link => "link", Kind.Slider => "slider", Kind.PageTab => "tab",
        Kind.Text or Kind.Entry or Kind.PasswordText or Kind.SpinButton or Kind.EditBar or Kind.Autocomplete =>
            // Something to read, and not to write in.
            !one.Is(State.Editable) && !one.Is(State.Focusable) && one.Kind == Kind.Text ? "text" : one.Is(State.MultiLine) ? "document" : "edit",
        Kind.Terminal or Kind.DocumentText or Kind.DocumentEmail or Kind.DocumentWeb or Kind.DocumentFrame or Kind.DocumentSpreadsheet or Kind.DocumentPresentation => "document",
        Kind.ListItem => "list item", Kind.TableRow => "list item", Kind.TableCell => "data item", Kind.TreeItem => "tree item",
        Kind.MenuItem or Kind.CheckMenuItem or Kind.RadioMenuItem or Kind.Menu => "menu item",
        Kind.Icon or Kind.Image => one.Has("Action") && one.Is(State.Focusable) ? "image" : "text",
        Kind.Label or Kind.Static or Kind.Heading or Kind.Paragraph or Kind.Caption or Kind.Notification or Kind.StatusBar => "text",
        Kind.ColumnHeader or Kind.RowHeader or Kind.TableColumnHeader or Kind.TableRowHeader => one.Has("Action") ? "header item" : "text",
        // Anything else that takes the keyboard and can be pressed is a button to a person.
        Kind.Panel or Kind.Section when one.Has("Action") && one.Is(State.Focusable) && one.Name.Length > 0 => "button",
        _ => null,
    };

    private static Element? ToElement(Seen one, Box box, bool inPage, string? called = null)
    {
        if (RoleOf(one) is not { } role) return null;
        var isPassword = one.Kind == Kind.PasswordText;
        var isReadOnly = role switch
        {
            "edit" => one.Is(State.ReadOnly) || !one.Is(State.Editable) && !one.Is(State.Focusable),
            // A terminal takes the keyboard, though it says that it can't be written in.
            "document" => one.IsPage || one.Kind != Kind.Terminal && !one.Is(State.Editable),
            "combo box" => !one.Is(State.Editable),
            _ => true,
        };
        // A page is a page, unless the whole of it is one text to write in.
        if (one.IsPage && one.Is(State.Editable) && one.Above().Any(a => a.IsPage)) isReadOnly = false;
        var name = called ?? (one.Name.Length > 0 ? one.Name : one.Description);
        if (name.Length == 0 && role == "text") name = Text.OneLine(one.Words, 300);
        if (name.Length == 0 && role is "edit" or "document" && !isReadOnly) name = role == "edit" ? "text field" : "text area";
        if (name.Length == 0) return null;
        // "￼" stands for a picture or a link in a text.
        name = name.Replace("\uFFFC", " ").Trim();
        if (name.Length == 0) return null;
        bool? on = one.Kind switch
        {
            Kind.CheckBox or Kind.CheckMenuItem or Kind.RadioMenuItem or Kind.Switch or Kind.RadioButton => one.Is(State.Checked),
            Kind.ToggleButton => one.Is(State.Pressed) || one.Is(State.Checked),
            _ => null,
        };
        var value = isPassword || role is not ("edit" or "document" or "combo box") || one.IsPage && isReadOnly ? null
            : Text.OneLine(one.Words?.Replace("\uFFFC", " ") ?? (role == "combo box" ? one.Below().FirstOrDefault(b => IsWords(b.Kind) && b.Name.Length > 0)?.Name : null), 2000);
        return new Element(role, Text.OneLine(name, 300))
        {
            Bounds = box, Enabled = one.Is(State.Sensitive) || one.Is(State.Enabled), Value = value, On = on, Selected = one.Is(State.Selected) || role == "radio button" && on == true, Focused = one.Is(State.Focused),
            IsPassword = isPassword, IsReadOnly = isReadOnly, InPage = inPage && role != "document", Handle = one.At, RuntimeId = one.At.Id,
        };
    }

    // One part, afresh --------------------------------------------------------------------------

    private static T? Quietly<T>(Func<Task<T>> what, T? otherwise = default)
    {
        try { return what().GetAwaiter().GetResult(); }
        catch (BusException) { return otherwise; }
    }

    /// <summary>Whether it is still there, with the same name and in the same place.</summary>
    public bool IsStill(Element element)
    {
        if (element.Handle is not Node at) return false;
        return Quietly(async () =>
        {
            var (states, name, box) = (StatesOf(at), NameOf(at), BoxOf(at));
            var is1 = await states.ConfigureAwait(false);
            if ((is1 >> (int)State.Showing & 1) == 0 || ((is1 >> (int)State.Sensitive & 1) != 0 || (is1 >> (int)State.Enabled & 1) != 0) != element.Enabled) return false;
            var said = Text.OneLine((await name.ConfigureAwait(false)).Trim(), 300);
            if (said.Length > 0 && said != element.Label) return false;
            var now = await box.ConfigureAwait(false);
            return now.Width == element.Bounds.Width && now.Height == element.Bounds.Height;
        });
    }

    public bool Is(Element element, bool on) => element.Handle is Node at && Quietly(() => StatesOf(at)) is var states && ((states >> (int)State.Checked & 1) != 0 || (states >> (int)State.Pressed & 1) != 0) == on;

    /// <summary>What it can do by itself: "click", "press". Nothing for a mere picture.</summary>
    private static string[] ActsOf(Node at) => Quietly(async () =>
    {
        var count = (await Bus.Apps.GetAsync(at.App, at.Path, "org.a11y.atspi.Action", "NActions", 1500).ConfigureAwait(false)).GetInt32();
        return await Task.WhenAll(Enumerable.Range(0, Math.Min(count, 6)).Select(i => Ask(at, "org.a11y.atspi.Action", "GetName", (m, _) => m.GetBodyReader().ReadString(), "i", (ref MessageWriter w) => w.WriteInt32(i)))).ConfigureAwait(false);
    }, []) ?? [];

    /// <summary>Pressed without a mouse. False when it has nothing of that kind.</summary>
    public bool Press(Element element)
    {
        if (element.Handle is not Node at) return false;
        var which = Array.FindIndex(ActsOf(at), a => a.ToLowerInvariant() is "click" or "press" or "activate" or "toggle" or "jump" or "select" or "check" or "uncheck" or "open" or "dodefault" or "do default" or "clicked" or "expand or contract");
        if (which < 0) return false;
        try { return Ask(at, "org.a11y.atspi.Action", "DoAction", (m, _) => m.GetBodyReader().ReadBool(), "i", (ref MessageWriter w) => w.WriteInt32(which), 1500).GetAwaiter().GetResult(); }
        // A button that opens a dialog may answer only when that is closed.
        catch (BusException e) when (e.InnerException is TimeoutException) { return true; }
        catch (BusException) { return false; }
    }

    /// <summary>The small X on a tab: the one button in it. A tab without one, or with more, is left alone.</summary>
    public bool PressInside(Element tab)
    {
        if (tab.Handle is not Node at) return false;
        var inside = Quietly(async () =>
        {
            var kids = (await KidsOf(at).ConfigureAwait(false)).Where(k => !k.IsNone).ToList();
            var kinds = await Task.WhenAll(kids.Select(KindOf)).ConfigureAwait(false);
            return kids.Zip(kinds).Where(k => (Kind)k.Second == Kind.PushButton).Select(k => k.First).ToList();
        }) ?? [];
        return inside.Count == 1 && Press(new Element("button", "") { Handle = inside[0] });
    }

    public bool Focus(Element element) => element.Handle is Node at && Quietly(() => Ask(at, Place, "GrabFocus", (m, _) => m.GetBodyReader().ReadBool()));

    /// <summary>Into view, for what a list has scrolled away.</summary>
    public void Reveal(Element element) { if (element.Handle is Node at) Quietly(() => Ask(at, Place, "ScrollTo", (m, _) => m.GetBodyReader().ReadBool(), "u", (ref MessageWriter w) => w.WriteUInt32(6))); }

    /// <summary>Picked in its list, with the others or alone.</summary>
    public bool Select(Element element, bool alone)
    {
        if (element.Handle is not Node at) return false;
        return Quietly(async () =>
        {
            const string face = "org.a11y.atspi.Selection";
            var parent = (await Bus.Apps.GetAsync(at.App, at.Path, Part, "Parent", 1500).ConfigureAwait(false));
            var list = new Node(parent.GetItem(0).GetString(), parent.GetItem(1).GetObjectPathAsString());
            var index = await Ask(at, Part, "GetIndexInParent", (m, _) => m.GetBodyReader().ReadInt32()).ConfigureAwait(false);
            if (index < 0) return false;
            if (alone) await Ask(list, face, "ClearSelection", (m, _) => m.GetBodyReader().ReadBool()).ConfigureAwait(false);
            return await Ask(list, face, "SelectChild", (m, _) => m.GetBodyReader().ReadBool(), "i", (ref MessageWriter w) => w.WriteInt32(index)).ConfigureAwait(false);
        });
    }

    public string? TextOf(Element element, int most = 100_000) => element.Handle is Node at ? Quietly(() => WordsOf(at, most)) : null;

    /// <summary>All of it at once, without the keyboard. False when the field doesn't take it.</summary>
    public bool SetText(Element element, string text) => element.Handle is Node at && Quietly(() => Ask(at, "org.a11y.atspi.EditableText", "SetTextContents", (m, _) => m.GetBodyReader().ReadBool(), "s", (ref MessageWriter w) => w.WriteString(text)));

    /// <summary>Marks the letters from `start` to `end`, as somebody would with the mouse.</summary>
    public bool Mark(Element element, int start, int end)
    {
        if (element.Handle is not Node at) return false;
        const string face = "org.a11y.atspi.Text";
        return Quietly(async () =>
        {
            Bus.Fill span = (ref MessageWriter w) => { w.WriteInt32(0); w.WriteInt32(start); w.WriteInt32(end); };
            if (await Ask(at, face, "SetSelection", (m, _) => m.GetBodyReader().ReadBool(), "iii", span).ConfigureAwait(false)) return true;
            return await Ask(at, face, "AddSelection", (m, _) => m.GetBodyReader().ReadBool(), "ii", (ref MessageWriter w) => { w.WriteInt32(start); w.WriteInt32(end); }).ConfigureAwait(false);
        });
    }

    public bool PutCaret(Element element, int at) => element.Handle is Node node && Quietly(() => Ask(node, "org.a11y.atspi.Text", "SetCaretOffset", (m, _) => m.GetBodyReader().ReadBool(), "i", (ref MessageWriter w) => w.WriteInt32(at)));

    /// <summary>The commands in the menu bar of an app that has one, without opening it.</summary>
    public IReadOnlyList<(string[] Path, Element Item)> Menus(ShellWindow window) => Quietly(async () =>
    {
        var all = new List<(string[], Element)>();
        if (Match(await TopsOf(window).ConfigureAwait(false), window) is not { } top) return all;
        // The bar is near the top of the window, so not all of it is looked through.
        var level = new List<Node> { top.At };
        for (var depth = 0; depth < 6 && level.Count is > 0 and < 200; depth++)
        {
            var kinds = await Task.WhenAll(level.Select(async n => { try { return (Kind)await KindOf(n).ConfigureAwait(false); } catch (BusException) { return default; } })).ConfigureAwait(false);
            if (Array.IndexOf(kinds, Kind.MenuBar) is >= 0 and var at) { await Into(level[at], []).ConfigureAwait(false); return all; }
            level = [.. (await Task.WhenAll(level.Select(async n => { try { return await KidsOf(n).ConfigureAwait(false); } catch (BusException) { return []; } })).ConfigureAwait(false)).SelectMany(k => k).Where(k => !k.IsNone)];
        }
        return all;

        async Task Into(Node menu, string[] path)
        {
            if (path.Length > 4 || all.Count > 800) return;
            var kids = (await KidsOf(menu).ConfigureAwait(false)).Where(k => !k.IsNone).Select(k => new Seen(k, null)).ToList();
            await Task.WhenAll(kids.Select(First).Concat(kids.Select(async k => { try { k.Name = (await NameOf(k.At).ConfigureAwait(false)).Trim(); } catch (BusException) { } }))).ConfigureAwait(false);
            foreach (var kid in kids.Where(k => k.Name.Length > 0))
            {
                string[] full = [.. path, kid.Name];
                if (kid.Kind == Kind.Menu) await Into(kid.At, full).ConfigureAwait(false);
                else all.Add((full, new Element("menu item", kid.Name) { Handle = kid.At, RuntimeId = kid.At.Id, Enabled = kid.Is(State.Sensitive) }));
            }
        }
    }, []) ?? [];

    // The field with the keyboard --------------------------------------------------------------

    private Node? _focused;

    /// <summary>Apps tell when the keyboard goes to another field; without that the whole window would be asked each time.</summary>
    public void Follow()
    {
        try
        {
            Bus.Apps.Tell(Registry, "/org/a11y/atspi/registry", Registry, "RegisterEvent", "sass", (ref MessageWriter w) => { w.WriteString("object:state-changed:focused"); w.WriteArray(Array.Empty<string>()); w.WriteString(""); });
            _ = Bus.Apps.Raw.WatchSignalAsync<(Node, string, int)>(null!, null!, "org.a11y.atspi.Event.Object", "StateChanged", (m, _) => { var r = m.GetBodyReader(); return (new Node(m.SenderAsString ?? "", m.PathAsString ?? ""), r.ReadString(), r.ReadInt32()); },
                (Notification<(Node At, string What, int On)> n) => { if (n.HasValue && n.Value is { What: "focused", On: 1 } one) _focused = one.At; }, ObserverFlags.None, false).AsTask();
        }
        catch (BusException e) { Log.Write("read", e.Message); }
    }

    public Element? Focused(WindowInfo window, ShellView view)
    {
        if (view.Of(window.Handle) is not { } front) return null;
        if (_focused is { } last && ProcessOf(last.App).GetAwaiter().GetResult() == front.Pid && One(last) is { Focused: true } known) return known;
        var found = Read(window, view).Items.LastOrDefault(i => i.Focused);
        if (found?.Handle is Node at) _focused = at;
        return found;
    }

    public bool HasKeyboard(Element element) => element.Handle is Node at && One(at) is { Focused: true };

    private static Element? One(Node at) => Quietly(async () =>
    {
        var one = new Seen(at, null);
        await First(one).ConfigureAwait(false);
        if (one.IsLost || !one.Is(State.Focused)) return null;
        await Rest(one).ConfigureAwait(false);
        if (WantsWords(one)) one.Words = await WordsOf(at, 20_000).ConfigureAwait(false);
        return ToElement(one, one.Box, false) ?? ToElement(one, one.Box, false, "?");
    });

    /// <summary>What stands in the field with the keyboard; null when it can't be read or is very long.</summary>
    public string? FocusedText(WindowInfo window, ShellView view)
    {
        if (Focused(window, view) is not { IsPassword: false, IsField: true } field) return null;
        return TextOf(field, 20_001) is { Length: <= 20_000 } text ? text : null;
    }
}
