using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace Tasklark.Win;

/// <summary>
/// Reads a window through UI Automation, the interface screen readers use. One cached query brings the
/// whole window, so a page of a thousand elements costs one trip to the other process, not a thousand.
/// </summary>
public sealed class ScreenReader
{
    private const int MaxItems = 1500;
    // Each is a trip of its own to the other process.
    private const int MaxAsked = 40;

    private static class Prop
    {
        public const int BoundingRectangle = 30001, ControlType = 30003, Name = 30005, IsEnabled = 30010, HasKeyboardFocus = 30008,
            ClassName = 30012, IsPassword = 30019, IsOffscreen = 30022, HelpText = 30013, RuntimeId = 30000, IsControlElement = 30016, FrameworkId = 30024,
            ValueValue = 30045, ValueIsReadOnly = 30046, ToggleState = 30086, IsSelected = 30079, IsValueAvailable = 30043,
            IsToggleAvailable = 30041, IsSelectionItemAvailable = 30036, IsInvokeAvailable = 30031, IsKeyboardFocusable = 30009,
            VerticallyScrollable = 30058, ScrollPercent = 30055;
    }

    private static readonly Dictionary<int, string> Roles = new()
    {
        [50000] = "button", [50002] = "check box", [50003] = "combo box", [50004] = "edit", [50005] = "link", [50006] = "image",
        [50007] = "list item", [50011] = "menu item", [50013] = "radio button", [50015] = "slider", [50016] = "spinner",
        [50019] = "tab", [50020] = "text", [50024] = "tree item", [50029] = "data item", [50030] = "document", [50031] = "split button",
        [50034] = "header", [50035] = "header item",
    };

    private readonly CUIAutomation8 _automation = new();
    private readonly IUIAutomationCacheRequest _cache, _kinds, _raw;
    private readonly IUIAutomationCondition _shown, _any, _aside, _text;

    public ScreenReader()
    {
        // An app that hangs must not hang Tasklark.
        _automation.ConnectionTimeout = 3000;
        _automation.TransactionTimeout = 4000;
        _cache = _automation.CreateCacheRequest();
        foreach (var property in new[]
        {
            Prop.BoundingRectangle, Prop.ControlType, Prop.Name, Prop.IsEnabled, Prop.HasKeyboardFocus, Prop.IsPassword, Prop.HelpText,
            Prop.RuntimeId, Prop.ValueValue, Prop.ValueIsReadOnly, Prop.ToggleState, Prop.IsSelected, Prop.IsValueAvailable,
            Prop.IsToggleAvailable, Prop.IsSelectionItemAvailable, Prop.IsInvokeAvailable, Prop.IsKeyboardFocusable, Prop.FrameworkId,
            Prop.VerticallyScrollable, Prop.ScrollPercent,
        }) _cache.AddProperty(property);
        // The elements stay live, so that one can be clicked later.
        _cache.AutomationElementMode = AutomationElementMode.AutomationElementMode_Full;
        _kinds = _automation.CreateCacheRequest();
        _kinds.AddProperty(Prop.ControlType);
        _kinds.AddProperty(Prop.ClassName);
        _any = _automation.CreateTrueCondition();
        _text = _automation.CreatePropertyCondition(Prop.ControlType, 50020);
        _shown = _automation.CreateAndCondition(
            _automation.CreatePropertyCondition(Prop.IsControlElement, true),
            _automation.CreatePropertyCondition(Prop.IsOffscreen, false));
        _raw = _cache.Clone();
        _raw.TreeFilter = _automation.RawViewCondition;
        // Texts that an app calls a mere part of something else.
        _aside = _automation.CreateAndCondition(
            _automation.CreateAndCondition(_automation.CreatePropertyCondition(Prop.IsControlElement, false), _automation.CreatePropertyCondition(Prop.IsOffscreen, false)),
            _automation.CreatePropertyCondition(Prop.ControlType, 50020));
    }

    public ScreenState Read(WindowInfo window)
    {
        var items = new List<Element>();
        bool partial = false, above = false;
        var dialogs = new List<string>();
        // An open menu or a dialog is a window of its own, over the one it belongs to.
        foreach (var popup in PopupsOf(window))
        {
            var before = items.Count;
            partial |= ReadInto(items, popup, window, ref above);
            if (Native.ClassOf(popup) == "#32770" || IsModal(popup)) MarkDialog(items, before, Native.TitleOf(popup), dialogs);
        }
        var start = items.Count;
        partial |= ReadAwake(items, window, ref above);
        if (Native.ClassOf(window.Handle) == "#32770") MarkDialog(items, start, window.Title, dialogs);
        return new ScreenState(window, items) { Partial = partial, HasAbove = above, Dialog = dialogs.Count > 0 ? string.Join(' ', dialogs) : null };
    }

    // When each window with a page in it was last asked.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, long> _asked = new();

    /// <summary>
    /// Browsers and apps built on one describe their pages only once somebody has asked, and the first answer has only a part of it.
    /// So a window that wasn't asked for a while is read until it says the same twice, and not at once.
    /// </summary>
    private bool ReadAwake(List<Element> items, WindowInfo window, ref bool above)
    {
        var start = items.Count;
        var before = above;
        var partial = ReadInto(items, window.Handle, window, ref above);
        if (!HasWebContent(window)) return partial;
        var since = Environment.TickCount64;
        var isNew = !_asked.TryGetValue(window.Handle, out var last) || since - last > 60_000;
        _asked[window.Handle] = since;
        // One that is covered by another says nothing of its page, however long one waits.
        if (!isNew || !IsInFront(window)) return partial;
        for (var had = items.Count - start; Environment.TickCount64 - since < 1500;)
        {
            Thread.Sleep(100);
            items.RemoveRange(start, items.Count - start);
            above = before;
            partial = ReadInto(items, window.Handle, window, ref above);
            var has = items.Count - start;
            if (has == had && Environment.TickCount64 - since >= 350 && items.Skip(start).Count(i => i.InPage) > 3) break;
            had = has;
        }
        _asked[window.Handle] = Environment.TickCount64;
        return partial;
    }

    private static bool IsInFront(WindowInfo window)
    {
        var front = Native.GetForegroundWindow();
        if (front == window.Handle || front == 0 || !Native.IsAppWindow(front)) return true;
        // Tasklark's own panel lies over it and covers next to nothing, as does a menu or a hint.
        Native.GetWindowThreadProcessId(front, out var process);
        return process == Environment.ProcessId;
    }

    private static bool IsModal(nint popup)
    {
        var owner = Native.GetWindow(popup, 4);
        // A modal dialog switches its owner off: WS_DISABLED.
        return owner != 0 && ((long)Native.GetWindowLongPtrW(owner, -16) & 0x08000000) != 0;
    }

    private static void MarkDialog(List<Element> items, int from, string title, List<string> dialogs)
    {
        var message = Text.OneLine(title + " " + string.Join(' ', items.Skip(from).Where(i => i.IsText).Select(i => i.Label)), 600);
        for (var i = from; i < items.Count; i++) items[i] = items[i] with { Dialog = message };
        dialogs.Add(message);
    }

    public static IEnumerable<nint> PopupsOf(WindowInfo window)
    {
        foreach (var other in Native.TopWindows())
        {
            if (other == window.Handle || !Native.IsWindowVisible(other) || Native.IsCloaked(other)) continue;
            Native.GetWindowThreadProcessId(other, out var process);
            if (process != window.ProcessId) continue;
            var name = Native.ClassOf(other);
            if (name == "#32768" || (Native.GetWindow(other, 4) is var owner && owner != 0 && Native.Root(owner) == window.Handle && !Native.BoundsOf(other).IsEmpty)) yield return other;
        }
    }

    /// <summary>True when something was left out.</summary>
    private bool ReadInto(List<Element> items, nint handle, WindowInfo window, ref bool above)
    {
        List<IUIAutomationElementArray> found = [];
        try
        {
            var root = _automation.ElementFromHandle(handle);
            if (root is null) return false;
            found = Under(root, handle, _shown);
        }
        catch (COMException) { return true; }
        var bounds = Native.BoundsOf(handle);
        var page = default(Box);
        var partial = false;
        var isBrowser = Urls.BrowserOf(window.Exe) is not null;
        List<(int At, Element Row, bool IsPressed)> nameless = [];
        List<Element> texts = [];
        foreach (var (part, i) in found.SelectMany(f => Enumerable.Range(0, f.Length).Select(i => (f, i))))
        {
            if (items.Count >= MaxItems) return true;
            IUIAutomationElement element;
            int type;
            try { element = part.GetElement(i); type = element.CachedControlType; }
            catch (COMException) { continue; }
            var box = ToBox(element.CachedBoundingRectangle);
            if (type == 50030 && HasWebContent(window) && box.Width > page.Width) page = box;
            if (Is(element, Prop.VerticallyScrollable) && Number(element, Prop.ScrollPercent) is >= 0 and var at)
            {
                partial |= at < 99.5;
                above |= at > 0.5;
            }
            if (box.Intersect(bounds).IsEmpty) continue;
            if (ToElement(element, type, box, page) is { } item)
            {
                items.Add(item);
                if (type == 50020) texts.Add(item);
            }
            else if (!isBrowser && (type is 50007 or 50024 or 50029 || Is(element, Prop.IsInvokeAvailable)) && ToElement(element, type, box, page, "?") is { } row)
                nameless.Add((items.Count, row, Is(element, Prop.IsInvokeAvailable)));
        }
        if (Rows.LackText(nameless, texts))
        {
            try
            {
                foreach (var part in Under(_automation.ElementFromHandle(handle), handle, _aside, _raw))
                    for (var i = 0; i < Math.Min(part.Length, MaxItems); i++)
                        if (part.GetElement(i) is var text && ToElement(text, 50020, ToBox(text.CachedBoundingRectangle), page) is { } said) texts.Add(said);
            }
            catch (COMException) { }
        }
        var asked = 0;
        foreach (var (at, row) in Rows.Named(nameless, texts, items, r => asked++ < MaxAsked ? TextsIn(r) : []).ToList().AsEnumerable().Reverse()) items.Insert(at, row);
        return partial;
    }

    /// <summary>The texts that belong to a control, wherever they are: Discord keeps the names of its servers in texts without a place.</summary>
    private IReadOnlyList<string> TextsIn(Element row)
    {
        try
        {
            return row.Handle is IUIAutomationElement e && e.FindAllBuildCache(TreeScope.TreeScope_Descendants, _text, _cache) is { } found
                ? [.. Enumerable.Range(0, Math.Min(found.Length, 4)).Select(i => Text.OneLine((found.GetElement(i).CachedName ?? "").Trim(), 100))] : [];
        }
        catch (COMException) { return []; }
    }

    /// <summary>
    /// All that is in a window. A browser that was covered by another window tells of the pages of its hidden tabs too,
    /// all of them over its tab bar. Those hang at the window itself, and the page that shows is within the browser's own frame.
    /// </summary>
    private List<IUIAutomationElementArray> Under(IUIAutomationElement root, nint handle, IUIAutomationCondition which, IUIAutomationCacheRequest? cache = null)
    {
        cache ??= _cache;
        if (Native.ClassOf(handle) == "Chrome_WidgetWin_1" && root.FindAllBuildCache(TreeScope.TreeScope_Children, _any, _kinds) is { } parts)
        {
            var all = Enumerable.Range(0, parts.Length).Select(parts.GetElement).ToList();
            if (all.Any(IsPage) && all.Any(p => p.CachedClassName == "BrowserRootView"))
                return [.. all.Where(p => !IsPage(p)).Select(p => p.FindAllBuildCache(TreeScope.TreeScope_Subtree, which, cache)).Where(f => f is not null)];
        }
        return root.FindAllBuildCache(TreeScope.TreeScope_Descendants, which, cache) is { } found ? [found] : [];

        static bool IsPage(IUIAutomationElement part) => part.CachedControlType == 50030;
    }

    private static bool HasWebContent(WindowInfo window) =>
        Native.ClassOf(window.Handle) is "Chrome_WidgetWin_1" or "MozillaWindowClass"
        || Native.ChildWindows(window.Handle).Any(c => Native.ClassOf(c) is "Chrome_RenderWidgetHostHWND" or "Chrome_WidgetWin_1");

    private static Box ToBox(tagRECT r) => new(r.left, r.top, r.right - r.left, r.bottom - r.top);
    private static bool Is(IUIAutomationElement e, int property) => e.GetCachedPropertyValue(property) is true;
    private static double Number(IUIAutomationElement e, int property) => e.GetCachedPropertyValue(property) is double d ? d : -1;

    private static Element? ToElement(IUIAutomationElement e, int type, Box box, Box page, string? called = null)
    {
        var invokes = Is(e, Prop.IsInvokeAvailable);
        if (!Roles.TryGetValue(type, out var role))
        {
            // A group or custom control that can be pressed is a button to a person.
            if (!invokes && !Is(e, Prop.IsToggleAvailable) && !Is(e, Prop.IsSelectionItemAvailable)) return null;
            role = Is(e, Prop.IsSelectionItemAvailable) ? "list item" : "button";
        }
        var name = called ?? (e.CachedName ?? "").Trim();
        var password = Is(e, Prop.IsPassword);
        var readOnly = !Is(e, Prop.IsValueAvailable) || Is(e, Prop.ValueIsReadOnly);
        // Rich editors have no Value pattern but take the keyboard.
        if (role == "document" && !Is(e, Prop.IsValueAvailable)) readOnly = !page.IsEmpty || !Is(e, Prop.IsKeyboardFocusable);
        if (role == "edit") readOnly = Is(e, Prop.IsValueAvailable) && Is(e, Prop.ValueIsReadOnly);
        string? value = null;
        if (password) value = null;
        else if (Is(e, Prop.IsValueAvailable) && role is "edit" or "combo box" or "document" or "slider" or "spinner")
            value = Text.OneLine(e.GetCachedPropertyValue(Prop.ValueValue) as string, 2000);
        if (role == "document" && !page.IsEmpty && readOnly) value = null;
        if (name.Length == 0) name = (e.GetCachedPropertyValue(Prop.HelpText) as string ?? "").Trim();
        if (name.Length == 0 && role is "edit" or "document" && !readOnly) name = role == "edit" ? "text field" : "text area";
        if (name.Length == 0) return null;
        if (role == "image" && !invokes) role = "text";
        if (role is "header" or "header item" && !invokes) role = "text";
        bool? on = Is(e, Prop.IsToggleAvailable) ? e.GetCachedPropertyValue(Prop.ToggleState) is 1 : null;
        var selected = Is(e, Prop.IsSelectionItemAvailable) && Is(e, Prop.IsSelected);
        if (role == "radio button") on = selected;
        return new Element(role, Text.OneLine(name, 300))
        {
            Bounds = box, Enabled = e.CachedIsEnabled != 0, Value = value, On = on, Selected = selected, Focused = e.CachedHasKeyboardFocus != 0,
            IsPassword = password, IsReadOnly = readOnly, InPage = !page.IsEmpty && page.Contains(box.CenterX, box.CenterY) && role != "document",
            Handle = e, RuntimeId = e.GetCachedPropertyValue(Prop.RuntimeId) is int[] id ? string.Join('.', id) : "",
        };
    }

    /// <summary>The scrolling area at a point, or the largest one of the window.</summary>
    public IUIAutomationScrollPattern? ScrollerFor(WindowInfo window, Box? near)
    {
        try
        {
            var root = _automation.ElementFromHandle(window.Handle);
            var condition = _automation.CreateAndCondition(_shown, _automation.CreatePropertyCondition(Prop.VerticallyScrollable, true));
            IUIAutomationElement? best = null;
            long bestSize = 0;
            foreach (var element in Under(root, window.Handle, condition).SelectMany(f => Enumerable.Range(0, f.Length).Select(f.GetElement)))
            {
                var box = ToBox(element.CachedBoundingRectangle);
                var size = (long)box.Width * box.Height;
                if (near is { } n)
                {
                    // The innermost area around the control.
                    if (!box.Contains(n.CenterX, n.CenterY)) continue;
                    if (best is null || size < bestSize) (best, bestSize) = (element, size);
                }
                else if (size > bestSize) (best, bestSize) = (element, size);
            }
            return best?.GetCurrentPattern(10004) as IUIAutomationScrollPattern;
        }
        catch (COMException) { return null; }
    }

    /// <summary>The field that has the keyboard, read afresh.</summary>
    public Element? FocusedElement()
    {
        try
        {
            var e = _automation.GetFocusedElementBuildCache(_cache);
            return e is null ? null : ToElement(e, e.CachedControlType, ToBox(e.CachedBoundingRectangle), default);
        }
        catch (COMException) { return null; }
    }

    /// <summary>What stands in the focused field; null when it cannot be read or is very long.</summary>
    public string? FocusedText()
    {
        const int most = 20_000;
        try
        {
            var e = _automation.GetFocusedElement();
            if (e is null || e.CurrentIsPassword != 0) return null;
            var text = e.GetCurrentPattern(10002) is IUIAutomationValuePattern value ? value.CurrentValue
                : e.GetCurrentPattern(10014) is IUIAutomationTextPattern document ? document.DocumentRange.GetText(most) : null;
            return text is { Length: < most } ? text : null;
        }
        catch (COMException) { return null; }
    }
}
